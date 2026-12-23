using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Enums;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>
/// Bug #15224 — reproducción (A-02, K-02/F-06): una fila aprobada es la identidad de la PERSONA y la usan varios trámites; un
/// cambio local (otro comprador en un trámite, activar el flujo manual) no puede quitársela a los demás.
/// </summary>
[Trait("Bug", "15224")]
public sealed class Bug15224IdentidadAprobadaTests
{
    private static readonly Guid Tenant = Guid.NewGuid();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();

    private static ProcedureInstanceBiometricValidation Aprobada(int haceDias) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = Tenant,
        ProcedureInstanceId = Guid.NewGuid(),
        PartyRole = "comprador",
        Name = "Persona A",
        DocumentType = "CC",
        DocumentNumber = "1111",
        Email = "a@example.test",
        Status = BiometricEstados.Aprobado,
        Provider = BiometricProviders.Kyverum,
        KyverumVerificationId = "kyv_15224",
        TokenHash = Guid.NewGuid().ToString("N"),
        ExpiresAt = DateTimeOffset.UtcNow.AddHours(1),
        CreatedAt = DateTimeOffset.UtcNow.AddDays(-haceDias),
        ValidatedAt = DateTimeOffset.UtcNow.AddDays(-haceDias),
    };

    /// <summary>OTRO trámite, ya aprobado, que se aprobó con esa identidad (regla «conserva la firma»).</summary>
    private static bool LaConservaUnTramiteAprobado(ProcedureInstanceBiometricValidation v) =>
        BiometricRules.EsAprobadaVigenteParaTramite(
            v, TramiteEstado.Aprobado, DateTimeOffset.UtcNow,
            salidaDeBorradorAt: DateTimeOffset.UtcNow.AddDays(-36), aprobadoAt: DateTimeOffset.UtcNow.AddDays(-35));

    private async Task CambiarCompradorYAsegurarAsync(ProcedureInstanceBiometricValidation previa)
    {
        var borrador = new ProcedureInstance
        {
            ProcedureType = ProcedureTypeFixture.For(TramiteModalidadEntradaCodes.MatriculaInicial),
            Id = previa.ProcedureInstanceId!.Value,
            TenantId = Tenant,
            ReferenceNumber = "TRM-2026-015224",
            Status = TramiteEstado.Borrador,
            CreatedAt = DateTimeOffset.UtcNow,
            Actors =
            {
                new ProcedureInstanceActor
                {
                    Id = Guid.NewGuid(), ActorType = "comprador", FullName = "Persona B",
                    DocumentType = "CC", DocumentNumber = "2222", Email = "b@example.test",
                },
            },
        };
        borrador.BiometricValidations.Add(previa);
        _repo.GetByIdWithBiometricsAndActorsAsync(borrador.Id, Tenant, Ct).Returns(borrador);

        var (_, error) = await new EnsureIdentityHandler(_repo).HandleAsync(borrador.Id, Tenant, "comprador", ct: Ct);
        error.Should().BeNull();
    }

    [Fact]
    public async Task Bug15224_A02_CambiarElCompradorDeUnTramite_NoExpiraLaIdentidadAprobadaDeLaPersonaAnterior()
    {
        var previa = Aprobada(haceDias: 2);

        await CambiarCompradorYAsegurarAsync(previa);

        previa.Status.Should().Be(BiometricEstados.Aprobado,
            "la identidad aprobada es de la persona A y sirve a sus otros trámites; el gate de este ya la excluye por documento");
    }

    [Fact]
    public async Task Bug15224_A02_CambiarElComprador_NoQuitaLaFirmaAUnTramiteAprobadoQueLaConservaba()
    {
        var previa = Aprobada(haceDias: 40);
        LaConservaUnTramiteAprobado(previa).Should().BeTrue("precondición: el trámite aprobado conserva la firma");

        await CambiarCompradorYAsegurarAsync(previa);

        LaConservaUnTramiteAprobado(previa).Should().BeTrue("editar otro trámite no puede cambiar un expediente aprobado");
    }

    [Fact]
    public async Task Bug15224_K02_ActivarManualSobreAprobadaVencida_NoQuitaLaFirmaAUnTramiteAprobado()
    {
        var vencida = Aprobada(haceDias: 40);
        _repo.GetBiometricByIdAsync(vencida.Id, Arg.Any<CancellationToken>()).Returns(vencida);
        LaConservaUnTramiteAprobado(vencida).Should().BeTrue("precondición: el trámite aprobado conserva la firma");
        var notifier = Substitute.For<IManualCaptureLinkNotifier>();
        notifier.NotifyAsync(Arg.Any<ManualCaptureLink>(), Arg.Any<CancellationToken>()).Returns(true);
        var handler = new ActivarIdentidadManualHandler(
            _repo, Substitute.For<IIdentityValidationAuditLog>(), notifier, new FakeManualCaptureTokenProtector(), TimeProvider.System);

        // Se acepte o se rechace la activación (o se haga sobre una fila nueva), el resultado esperado es el mismo.
        await handler.HandleAsync(new ActivarIdentidadManualCommand(vencida.Id, Guid.NewGuid()), Ct);

        LaConservaUnTramiteAprobado(vencida).Should().BeTrue(
            "activar el flujo manual no puede borrar la aprobación histórica que usó un trámite aprobado");
    }
}
