using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using Flit.Tramites.Domain.Tramites.Services;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.Consultations;

public sealed class RuntPersonManualConfirmationHandlerTests
{
    private static readonly Guid Id = Guid.NewGuid();
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();

    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly IConsultationProviderRegistry _registry = Substitute.For<IConsultationProviderRegistry>();
    private readonly IConsultationTenantOverrideProvider _overrides = Substitute.For<IConsultationTenantOverrideProvider>();
    private readonly List<ProcedureInstanceEvent> _events = [];
    private readonly RuntPersonManualConfirmationHandler _sut;

    public RuntPersonManualConfirmationHandlerTests()
    {
        _sut = new RuntPersonManualConfirmationHandler(_repo, _overrides, _registry);
        _registry.Resolve("verifik_simit").Returns((IConsultationProvider?)null);
        _repo.GetByIdAsync(Id, TenantId, Arg.Any<CancellationToken>()).Returns(new ProcedureInstance
        {
            ProcedureType = ProcedureTypeFixture.Matricula,
            Id = Id,
            TenantId = TenantId,
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "TRM-2026-000001",
            Status = TramiteEstado.Borrador,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        _repo.ListRuntNoDataDocumentKeysAsync(Id, TenantId, Arg.Any<CancellationToken>())
            .Returns(new HashSet<string> { RuntPersonaConsultada.Key("CC", "123") });
        _repo.When(r => r.AddEventAsync(Arg.Any<ProcedureInstanceEvent>(), Arg.Any<CancellationToken>()))
            .Do(call => _events.Add(call.Arg<ProcedureInstanceEvent>()));
    }

    [Fact]
    public async Task ConEvidenciaSinDatos_RegistraElEventoYDevuelveLaPersona()
    {
        var (result, error) = await _sut.HandleAsync(
            Id, TenantId, "cc", " 123 ", "  ANA   MARIA ", "PEREZ GOMEZ", UserId, TestContext.Current.CancellationToken);

        error.Should().BeNull();
        result!.Found.Should().BeTrue();
        result.FullName.Should().Be("ANA MARIA PEREZ GOMEZ");
        result.FirstName.Should().Be("ANA MARIA");
        result.LastName.Should().Be("PEREZ GOMEZ");
        result.Mode.Should().Be("manual");
        result.Source.Should().Be("MANUAL_CONFIRMATION");

        var evt = _events.Should().ContainSingle().Which;
        evt.Tipo.Should().Be(RuntPersonaConsultada.TipoConfirmadaManual);
        evt.CreatedBy.Should().Be(UserId);
        evt.CreatedAt.Should().NotBe(default);
        evt.Payload.Should().Contain("ANA MARIA").And.Contain("PEREZ GOMEZ");
        RuntPersonaConsultada.KeyFromPayload(evt.Payload).Should().Be("CC|123");
        await _repo.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ConMultas_DevuelveElDetalleDelSimit()
    {
        var multas = FinesCheckFactory.Multas("verifik_simit", 1, 344_730m,
            [new FineDetail("256120010000", "2024-05-01", 344_730m, "STRIA SABANETA", "Pendiente", "Semáforo en rojo")]);
        var simit = Simit(new ConsultationResult("verifik_simit", "yellow", [multas], []));

        var (result, _) = await ConfirmarAsync();

        result!.HasPendingFines.Should().BeTrue();
        result.FinesUnavailable.Should().BeFalse();
        result.Fines.Should().ContainSingle().Which.Numero.Should().Be("256120010000");
        result.NroPazYSalvo.Should().BeNull();
        await simit.Received(1).ConsultAsync(
            Arg.Is<ConsultationContext>(c => c.FieldValues["owner_document_number"] == "123"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SinMultas_QuedaVerificadoYSinDetalle()
    {
        Simit(new ConsultationResult("verifik_simit", "green", [FinesCheckFactory.Multas("verifik_simit", 0, 0m)], []));

        var (result, _) = await ConfirmarAsync();

        result!.HasPendingFines.Should().BeFalse();
        result.FinesUnavailable.Should().BeFalse();
        result.Fines.Should().BeNull();
        result.NroPazYSalvo.Should().BeNull();
    }

    [Theory]
    [InlineData("caido")]
    [InlineData("excepcion")]
    [InlineData("sin_proveedor")]
    public async Task SimitNoDisponible_ConfirmaIgualSinDecirPazYSalvo(string caso)
    {
        if (caso == "caido")
        {
            Simit(new ConsultationResult("verifik_simit", "yellow",
                [new ConsultationCheck("provider", "Consulta SIMIT", "warn", "verifik_simit", "no disponible")], []));
        }
        else if (caso == "excepcion")
        {
            var roto = Substitute.For<IConsultationProvider>();
            roto.Key.Returns("verifik_simit");
            roto.ConsultAsync(Arg.Any<ConsultationContext>(), Arg.Any<CancellationToken>())
                .Returns<ConsultationResult>(_ => throw new HttpRequestException("x"));
            _registry.Resolve("verifik_simit").Returns(roto);
        }

        var (result, error) = await ConfirmarAsync();

        error.Should().BeNull();
        result!.Found.Should().BeTrue();
        result.FinesUnavailable.Should().BeTrue();
        result.HasPendingFines.Should().BeFalse();
        result.Fines.Should().BeNull();
        result.NroPazYSalvo.Should().BeNull();
        _events.Should().ContainSingle();
    }

    [Fact]
    public async Task SimitSimulado_NuncaSeLeeComoPazYSalvo()
    {
        Simit(new ConsultationResult("verifik_simit", "green", [FinesCheckFactory.Multas("verifik_simit", 0, 0m)], [])
        {
            Simulado = true,
        });

        var (result, _) = await ConfirmarAsync();

        result!.FinesUnavailable.Should().BeTrue();
        result.HasPendingFines.Should().BeFalse();
    }

    [Theory]
    [InlineData("María José", "O'Neill-Pérez")]
    [InlineData("MUÑOZ", "St. John D’Ávila")]
    public async Task NombresConTildesApostrofoGuionYPunto_SeAceptan(string nombres, string apellidos)
    {
        var (_, error) = await _sut.HandleAsync(
            Id, TenantId, "CC", "123", nombres, apellidos, UserId, TestContext.Current.CancellationToken);

        error.Should().BeNull();
    }

    [Theory]
    [InlineData("CC", "123", "ANA2", "PEREZ")]
    [InlineData("CC", "123", "ANA", "<script>")]
    [InlineData("CC", "123", "...", "PEREZ")]
    [InlineData("CC", "123", "ANA", "PEREZ_GOMEZ")]
    [InlineData("CCCCCCCCCCC", "123", "ANA", "PEREZ")]
    [InlineData("CC", "1234567890123456789012345678901", "ANA", "PEREZ")]
    public async Task DatosFueraDeLoPermitido_400(string tipo, string numero, string nombres, string apellidos)
    {
        var (_, error) = await _sut.HandleAsync(
            Id, TenantId, tipo, numero, nombres, apellidos, UserId, TestContext.Current.CancellationToken);

        error.Should().Be("invalid_request");
        _events.Should().BeEmpty();
    }

    [Fact]
    public void SoloVale_SiLaUltimaRespuestaFueSinDatos()
    {
        var a = RuntPersonaConsultada.Payload("CC", "1");
        var b = RuntPersonaConsultada.Payload("CC", "2");

        // Del más reciente al más antiguo: el 1 se encontró después; el 2 quedó sin datos.
        var vigentes = RuntPersonaConsultada.ClavesSinDatosVigentes(
        [
            (RuntPersonaConsultada.Tipo, a),
            (RuntPersonaConsultada.TipoSinDatos, b),
            (RuntPersonaConsultada.TipoSinDatos, a),
            (RuntPersonaConsultada.Tipo, b),
        ]);

        vigentes.Should().BeEquivalentTo("CC|2");
    }

    private Task<(RuntPersonDto? Result, string? Error)> ConfirmarAsync() =>
        _sut.HandleAsync(Id, TenantId, "CC", "123", "ANA", "PEREZ", UserId, TestContext.Current.CancellationToken);

    private IConsultationProvider Simit(ConsultationResult result)
    {
        var provider = Substitute.For<IConsultationProvider>();
        provider.Key.Returns("verifik_simit");
        provider.ConsultAsync(Arg.Any<ConsultationContext>(), Arg.Any<CancellationToken>()).Returns(result);
        _registry.Resolve("verifik_simit").Returns(provider);
        return provider;
    }

    [Theory]
    [InlineData("CC", "999")]
    [InlineData("CE", "123")]
    public async Task SinEvidenciaParaEseDocumento_NoSePermite(string type, string number)
    {
        var (result, error) = await _sut.HandleAsync(
            Id, TenantId, type, number, "ANA", "PEREZ", UserId, TestContext.Current.CancellationToken);

        result.Should().BeNull();
        error.Should().Be("manual_confirmation_not_allowed");
        _events.Should().BeEmpty();
        await _repo.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("  ", "PEREZ")]
    [InlineData("ANA", null)]
    public async Task NombresYApellidosSonObligatorios(string? nombres, string? apellidos)
    {
        var (_, error) = await _sut.HandleAsync(
            Id, TenantId, "CC", "123", nombres, apellidos, UserId, TestContext.Current.CancellationToken);

        error.Should().Be("invalid_request");
        _events.Should().BeEmpty();
    }

    [Fact]
    public async Task InstanciaDeOtroTenant_NoSeEncuentra()
    {
        var (_, error) = await _sut.HandleAsync(
            Id, Guid.NewGuid(), "CC", "123", "ANA", "PEREZ", UserId, TestContext.Current.CancellationToken);

        error.Should().Be("instance_not_found");
    }
}
