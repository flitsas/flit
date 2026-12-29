using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.Identity.Events;
using Flit.Tramites.Application.Tests.Identity;
using Flit.Tramites.Application.UseCases.Persons;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Identity;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>
/// Bug #15314 — corregir el correo de una persona con validación manual abierta rota el enlace y lo envía al correo nuevo:
/// desde el trámite (guardado de actores) y, sin trámite, desde la prevalidación (editar y reenviar).
/// </summary>
public sealed class Bug15314CorregirContactoManualTests
{
    private static readonly Guid User = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly Guid _tenant = Guid.NewGuid();
    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly ICatalogRepository _catalog = Substitute.For<ICatalogRepository>();
    private readonly IKyverumVerifyClient _kyverum = Substitute.For<IKyverumVerifyClient>();
    private readonly IIdentityValidationEventPublisher _events = Substitute.For<IIdentityValidationEventPublisher>();
    private readonly IIdentityValidationAuditLog _audit = Substitute.For<IIdentityValidationAuditLog>();
    private readonly IManualCaptureLinkNotifier _notifier = Substitute.For<IManualCaptureLinkNotifier>();
    private readonly FakeManualCaptureTokenProtector _tokens = new();
    private readonly List<ManualCaptureLink> _enviados = [];
    private readonly List<IdentityValidationAuditEntry> _trazas = [];

    public Bug15314CorregirContactoManualTests()
    {
        _notifier.NotifyAsync(Arg.Do<ManualCaptureLink>(_enviados.Add), Arg.Any<CancellationToken>()).Returns(true);
        _audit.LogAsync(Arg.Do<IdentityValidationAuditEntry>(_trazas.Add), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        _catalog.GetProcedureEntityByCodeAsync("BUYER", Arg.Any<CancellationToken>())
            .Returns(new ProcedureEntity { Id = Guid.NewGuid(), Code = "BUYER", Name = "Comprador" });
    }

    private PutActorsHandler Put(bool kyverum = true)
    {
        var verify = new IniciarKyverumVerifyHandler(_repo, _kyverum, new FakeWebhookSecretProtector(), _events, _audit);
        var options = new BiometricsProviderOptions
        {
            Provider = kyverum ? BiometricProviders.Kyverum : BiometricProviders.Mock,
        };
        return new PutActorsHandler(
            _repo, _catalog, options, verify, Substitute.For<IPersonDataConsentRepository>(),
            identityAudit: _audit, manualNotifier: _notifier, manualTokenProtector: _tokens);
    }

    private ProcedureInstance Tramite(params (string Doc, string Email, int Ordinal)[] compradores)
    {
        var instance = new ProcedureInstance
        {
            ProcedureType = ProcedureTypeFixture.For("matricula_inicial"),
            Id = Guid.NewGuid(),
            TenantId = _tenant,
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "TRM-2026-000001",
            Status = TramiteEstado.Borrador,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        foreach (var (doc, email, ordinal) in compradores)
        {
            instance.Actors.Add(new ProcedureInstanceActor
            {
                Id = Guid.NewGuid(),
                TenantId = _tenant,
                ProcedureInstanceId = instance.Id,
                ActorType = "comprador",
                DocumentType = "CC",
                DocumentNumber = doc,
                FullName = "Persona " + doc,
                Email = email,
                Ordinal = ordinal,
                OwnershipPercentage = compradores.Length == 1 ? null : 50m,
            });
        }

        _repo.GetByIdWithBiometricsAndActorsAsync(instance.Id, _tenant, Arg.Any<CancellationToken>()).Returns(instance);
        return instance;
    }

    private static ActorInput Actor(string doc, string email, int ordinal = 1, decimal? porcentaje = null, string? nombre = null) =>
        new("comprador", "CC", doc, nombre ?? "Persona " + doc, email, null, Ordinal: ordinal, Porcentaje: porcentaje);

    private ProcedureInstanceBiometricValidation Manual(
        string doc, string email, string status = BiometricEstados.ManualActivo, Guid? instanceId = null)
    {
        var v = new ProcedureInstanceBiometricValidation
        {
            Id = Guid.NewGuid(),
            TenantId = _tenant,
            ProcedureInstanceId = instanceId,
            Name = "Persona " + doc,
            DocumentType = "CC",
            DocumentNumber = doc,
            Email = email,
            RegisteredEmail = email,
            Status = status,
            Provider = BiometricProviders.Manual,
            TokenHash = BiometricToken.Hash("token-viejo-" + doc),
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(5),
            ManualActivatedAt = DateTimeOffset.UtcNow.AddDays(-1),
            RejectionReasonCode = status == BiometricEstados.Rechazado ? ManualRejectionReasons.ImagenBorrosa : null,
        };
        _repo.FindFlujoManualAbiertoAsync(_tenant, "CC", doc, null, null, Arg.Any<CancellationToken>()).Returns(v);
        return v;
    }

    // ── Desde el trámite ─────────────────────────────────────────────────────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Tramite_CorreoNuevo_RotaEnlace_EnviaAlCorreoNuevo_YAudita(bool kyverum)
    {
        var tramite = Tramite(("100", "malo@x.com", 1));
        var v = Manual("100", "malo@x.com"); // de otro trámite o prevalidación: la identidad se comparte.
        var hashViejo = v.TokenHash;

        var (result, error) = await Put(kyverum).HandleAsync(
            tramite.Id, _tenant, new PutActorsRequest([Actor("100", "bueno@x.com")]), User, Ct);

        error.Should().BeNull();
        v.Email.Should().Be("bueno@x.com");
        v.RegisteredEmail.Should().Be("malo@x.com");
        v.TokenHash.Should().NotBe(hashViejo);
        v.Status.Should().Be(BiometricEstados.ManualActivo);
        _enviados.Should().ContainSingle().Which.RecipientEmail.Should().Be("bueno@x.com");
        BiometricToken.Hash(_enviados[0].Token).Should().Be(v.TokenHash);
        result!.EnlacesManuales.Should().ContainSingle()
            .Which.Should().Be(new EnlaceManualActualizado("comprador", 1, v.Id, true));
        var cambio = _trazas.Single(t => t.Stage == IdentityValidationAuditStages.ContactEdited);
        cambio.Detail.Should().Contain("correo_anterior=ma***@x.com").And.Contain("correo_nuevo=bu***@x.com")
            .And.Contain($"usuario={User}");
        _trazas.Should().NotContain(t => (t.Detail ?? "").Contains("bueno@x.com") || (t.Message ?? "").Contains("bueno@x.com"));
        await _kyverum.DidNotReceiveWithAnyArgs().StartVerificationAsync(default!, Ct);
    }

    [Fact]
    public async Task Tramite_DosCompradores_CambiarUnoNoTocaAlOtro()
    {
        var tramite = Tramite(("100", "uno@x.com", 1), ("200", "dos@x.com", 2));
        var uno = Manual("100", "uno@x.com", instanceId: tramite.Id);
        var dos = Manual("200", "dos@x.com", instanceId: tramite.Id);
        var hashUno = uno.TokenHash;

        var (result, error) = await Put().HandleAsync(tramite.Id, _tenant, new PutActorsRequest(
            [Actor("100", "uno@x.com", 1, 50m), Actor("200", "dos-bien@x.com", 2, 50m)]), User, Ct);

        error.Should().BeNull();
        uno.TokenHash.Should().Be(hashUno);
        uno.Email.Should().Be("uno@x.com");
        dos.Email.Should().Be("dos-bien@x.com");
        _enviados.Should().ContainSingle().Which.ValidationId.Should().Be(dos.Id);
        result!.EnlacesManuales.Should().ContainSingle().Which.Ordinal.Should().Be(2);
    }

    [Fact]
    public async Task Tramite_SoloNombre_SincronizaSinReenviar()
    {
        var tramite = Tramite(("100", "a@x.com", 1));
        var v = Manual("100", "a@x.com", instanceId: tramite.Id);
        var hash = v.TokenHash;

        var (result, _) = await Put().HandleAsync(
            tramite.Id, _tenant, new PutActorsRequest([Actor("100", "a@x.com", nombre: "Nombre Corregido")]), User, Ct);

        v.Name.Should().Be("Nombre Corregido");
        v.TokenHash.Should().Be(hash);
        _enviados.Should().BeEmpty();
        result!.EnlacesManuales.Should().BeNull();
    }

    [Theory]
    [InlineData(BiometricEstados.PendienteRevisionManual)]
    [InlineData(BiometricEstados.Aprobado)]
    public async Task Tramite_ManualEnOtroEstado_NoSeToca(string status)
    {
        var tramite = Tramite(("100", "malo@x.com", 1));
        var v = Manual("100", "malo@x.com", status, tramite.Id);
        var hash = v.TokenHash;

        var (result, error) = await Put().HandleAsync(
            tramite.Id, _tenant, new PutActorsRequest([Actor("100", "bueno@x.com")]), User, Ct);

        error.Should().BeNull();
        v.Email.Should().Be("malo@x.com");
        v.TokenHash.Should().Be(hash);
        v.Status.Should().Be(status);
        _enviados.Should().BeEmpty();
        result!.EnlacesManuales.Should().BeNull();
    }

    [Fact]
    public async Task Tramite_SinCambioDeCorreo_AunqueLaValidacionDifiera_NoReenvia()
    {
        var tramite = Tramite(("100", "viejo@x.com", 1));
        var v = Manual("100", "corregido-en-otro-tramite@x.com");

        await Put().HandleAsync(tramite.Id, _tenant, new PutActorsRequest([Actor("100", "viejo@x.com")]), User, Ct);

        v.Email.Should().Be("corregido-en-otro-tramite@x.com");
        _enviados.Should().BeEmpty();
    }

    [Fact]
    public async Task Tramite_CorreoNoSale_LoInforma()
    {
        var tramite = Tramite(("100", "malo@x.com", 1));
        Manual("100", "malo@x.com", instanceId: tramite.Id);
        _notifier.NotifyAsync(Arg.Any<ManualCaptureLink>(), Arg.Any<CancellationToken>()).Returns(false);

        var (result, error) = await Put().HandleAsync(
            tramite.Id, _tenant, new PutActorsRequest([Actor("100", "bueno@x.com")]), User, Ct);

        error.Should().BeNull();
        result!.EnlacesManuales.Should().ContainSingle().Which.Enviado.Should().BeFalse();
    }

    private void AssertRechazadaConEnlaceNuevo(ProcedureInstanceBiometricValidation v, string hashViejo)
    {
        v.Email.Should().Be("bueno@x.com");
        v.TokenHash.Should().NotBe(hashViejo);
        v.Status.Should().Be(BiometricEstados.Rechazado);
        v.RejectionReasonCode.Should().Be(ManualRejectionReasons.ImagenBorrosa);
        var enlace = _enviados.Should().ContainSingle().Which;
        enlace.RecipientEmail.Should().Be("bueno@x.com");
        enlace.RejectionReasonLabel.Should().Be(ManualRejectionReasons.LabelFor(ManualRejectionReasons.ImagenBorrosa));
    }

    [Fact]
    public async Task Tramite_RechazadaEsperandoCaptura_RotaEnlace_SinCambiarEstadoNiMotivo()
    {
        var tramite = Tramite(("100", "malo@x.com", 1));
        var v = Manual("100", "malo@x.com", BiometricEstados.Rechazado, tramite.Id);
        var hash = v.TokenHash;

        var (result, error) = await Put().HandleAsync(
            tramite.Id, _tenant, new PutActorsRequest([Actor("100", "bueno@x.com")]), User, Ct);

        error.Should().BeNull();
        result!.EnlacesManuales.Should().ContainSingle().Which.ValidationId.Should().Be(v.Id);
        AssertRechazadaConEnlaceNuevo(v, hash);
    }

    [Fact]
    public async Task Editar_RechazadaEsperandoCaptura_RotaEnlace_SinCambiarEstadoNiMotivo()
    {
        var (_, v) = Prevalidacion(BiometricEstados.Rechazado);
        var hash = v.TokenHash;

        var (result, error, _) = await Editar().HandleAsync(
            _tenant, v.Id, new EditarPrevalidacionRequest(Email: "bueno@x.com"), User, Ct);

        error.Should().BeNull();
        result!.EnlaceManualEnviado.Should().BeTrue();
        AssertRechazadaConEnlaceNuevo(v, hash);
    }

    [Fact]
    public async Task Reenviar_RechazadaEsperandoCaptura_RegeneraEnlaceConElMotivo()
    {
        var (_, v) = Prevalidacion(BiometricEstados.Rechazado);
        v.Email = "bueno@x.com";
        var hash = v.TokenHash;
        var handler = new ReenviarPrevalidacionHandler(
            _repo, _kyverum, new BiometricsProviderOptions { Provider = BiometricProviders.Kyverum },
            new FakeWebhookSecretProtector(), _events, _audit, null, _notifier, _tokens);

        var (result, error, _) = await handler.HandleAsync(_tenant, v.Id, User, Ct);

        error.Should().BeNull();
        result!.EnlaceManualEnviado.Should().BeTrue();
        AssertRechazadaConEnlaceNuevo(v, hash);
    }

    // ── Desde la prevalidación ───────────────────────────────────────────────

    private (Person Person, ProcedureInstanceBiometricValidation V) Prevalidacion(
        string status = BiometricEstados.ManualActivo)
    {
        var v = Manual("100", "malo@x.com", status);
        var person = new Person
        {
            Id = Guid.NewGuid(),
            TenantId = _tenant,
            DocumentType = "CC",
            DocumentNumber = "100",
            FullName = v.Name,
            Email = v.Email,
            PersonType = PersonTypes.Natural,
        };
        v.PersonId = person.Id;
        v.Person = person;
        _repo.GetBiometricByIdWithPersonAsync(v.Id, _tenant, Arg.Any<CancellationToken>()).Returns(v);
        return (person, v);
    }

    private EditarPrevalidacionHandler Editar() => new(
        _repo, _kyverum, new BiometricsProviderOptions { Provider = BiometricProviders.Kyverum },
        new FakeWebhookSecretProtector(), _events, _audit, null, _notifier, _tokens);

    [Fact]
    public async Task Tramite_PrevalidacionManual_SincronizaTambienLaPersona()
    {
        var tramite = Tramite(("100", "malo@x.com", 1));
        var (person, _) = Prevalidacion();

        await Put().HandleAsync(tramite.Id, _tenant, new PutActorsRequest([Actor("100", "bueno@x.com")]), User, Ct);

        person.Email.Should().Be("bueno@x.com");
    }

    [Fact]
    public async Task Editar_Manual_CorreoNuevo_RotaEnlaceYEnvia()
    {
        var (person, v) = Prevalidacion();
        var hash = v.TokenHash;

        var (result, error, _) = await Editar().HandleAsync(
            _tenant, v.Id, new EditarPrevalidacionRequest(Email: "bueno@x.com"), User, Ct);

        error.Should().BeNull();
        result!.Resent.Should().BeTrue();
        result.EnlaceManualEnviado.Should().BeTrue();
        result.CaptureUrl.Should().BeNull();
        v.Email.Should().Be("bueno@x.com");
        person.Email.Should().Be("bueno@x.com");
        v.TokenHash.Should().NotBe(hash);
        v.Provider.Should().Be(BiometricProviders.Manual);
        _enviados.Should().ContainSingle().Which.RecipientEmail.Should().Be("bueno@x.com");
        await _kyverum.DidNotReceiveWithAnyArgs().StartVerificationAsync(default!, Ct);
    }

    [Fact]
    public async Task Editar_Manual_SoloNombre_NoReenvia_YConservaElCorreoDeLaFila()
    {
        var (person, v) = Prevalidacion();
        person.Email = "persona-atrasada@x.com";

        var (result, error, _) = await Editar().HandleAsync(
            _tenant, v.Id, new EditarPrevalidacionRequest(Name: "Otro Nombre"), User, Ct);

        error.Should().BeNull();
        result!.Resent.Should().BeFalse();
        v.Name.Should().Be("Otro Nombre");
        v.Email.Should().Be("malo@x.com");
        _enviados.Should().BeEmpty();
        _trazas.Should().ContainSingle().Which.Detail.Should().Contain("nombre_nuevo=O***");
    }

    [Theory]
    [InlineData(BiometricEstados.PendienteRevisionManual)]
    public async Task Editar_ManualEnOtroEstado_CorreoNuevo_Rechaza(string status)
    {
        var (_, v) = Prevalidacion(status);

        var (_, error, _) = await Editar().HandleAsync(
            _tenant, v.Id, new EditarPrevalidacionRequest(Email: "bueno@x.com"), User, Ct);

        error.Should().Be("identidad_manual");
        v.Email.Should().Be("malo@x.com");
        v.Status.Should().Be(status);
        await _repo.DidNotReceiveWithAnyArgs().SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task Editar_AsociadaATramite_SigueRechazando()
    {
        var (_, v) = Prevalidacion();
        v.ProcedureInstanceId = Guid.NewGuid();

        var (_, error, _) = await Editar().HandleAsync(
            _tenant, v.Id, new EditarPrevalidacionRequest(Email: "bueno@x.com"), User, Ct);

        error.Should().Be("no_editable");
        _enviados.Should().BeEmpty();
    }

    [Fact]
    public async Task Reenviar_ManualSinTramite_RegeneraEnlaceAlCorreoDeLaFila()
    {
        var (_, v) = Prevalidacion();
        var hash = v.TokenHash;
        var handler = new ReenviarPrevalidacionHandler(
            _repo, _kyverum, new BiometricsProviderOptions { Provider = BiometricProviders.Kyverum },
            new FakeWebhookSecretProtector(), _events, _audit, null, _notifier, _tokens);

        var (result, error, _) = await handler.HandleAsync(_tenant, v.Id, User, Ct);

        error.Should().BeNull();
        result!.EnlaceManualEnviado.Should().BeTrue();
        result.CaptureUrl.Should().BeEmpty();
        v.TokenHash.Should().NotBe(hash);
        _enviados.Should().ContainSingle().Which.RecipientEmail.Should().Be("malo@x.com");
        await _kyverum.DidNotReceiveWithAnyArgs().StartVerificationAsync(default!, Ct);
    }
}
