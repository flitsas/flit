using System.Text.Json;
using Flit.Infrastructure.Runt;
using Flit.Tramites.Application.UseCases.ReturnRequests;
using Flit.Tramites.Application.UseCases.RuntConfirmation;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.RuntConfirmation;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Flit.Infrastructure.Tests.RuntConfirmation;

/// <summary>
/// HU #15121 — la devolución de estado solo se bloquea si el trámite ya está APROBADO en el RUNT (criterio de
/// Confirmación RUNT), no porque el proveedor devuelva el vehículo. Proveedor simulado: nunca se llama al real.
/// </summary>
public sealed class RuntReturnRequestCheckerTests
{
    private static readonly DateTimeOffset Radicado = new(2026, 9, 10, 12, 0, 0, TimeSpan.FromHours(-5));
    private static readonly RuntDocument Comprador = new("CC", "9000000001");
    private static readonly RuntDocument Vendedor = new("CC", "9000000002");

    private readonly IRuntVehicleRawClient _client = Substitute.For<IRuntVehicleRawClient>();
    private readonly IRuntConfirmationSettingsRepository _settings = Substitute.For<IRuntConfirmationSettingsRepository>();
    private readonly IRuntConfirmationStore _store = Substitute.For<IRuntConfirmationStore>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public RuntReturnRequestCheckerTests() =>
        _settings.GetAsync(Arg.Any<CancellationToken>())
            .Returns(new RuntConfirmationSettings { ProviderKey = RuntConfirmationProviderKeys.Kyverum });

    // ── Vehículo existente sin aprobaciones ──────────────────────────────────

    /// <summary>La forma vista en el RUNT real con un VIN nuevo: existe, sin placa ni organismo y sin solicitudes.</summary>
    [Fact]
    public async Task VehiculoPrecargado_SinPlacaNiSolicitudes_SePermite()
    {
        Responde(Vehiculo(placa: ""));

        (await CheckAsync(Matricula())).Should().Be(RuntCheckOutcome.NotRegistered);

        await _client.Received(1).ConsultAsync(Arg.Any<string>(), Arg.Any<RuntRawQuery>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("AUTORIZADA")]
    [InlineData("APROBADA")]
    public async Task SolicitudAprobadaDesdeLaRadicacion_SeBloquea(string estado)
    {
        Responde(Vehiculo(placa: "ABC123", solicitudes: [Solicitud(estado, "2026-09-12")]));

        (await CheckAsync(Matricula(plate: "ABC123"))).Should().Be(RuntCheckOutcome.AlreadyRegistered);
    }

    [Theory]
    [InlineData("REGISTRADA", "2026-09-12")] // radicada sin autorizar: Pending
    [InlineData("RECHAZADA", "2026-09-12")]  // Discrepancy
    [InlineData("AUTORIZADA", "2026-09-01")] // anterior a la radicación: no cuenta
    public async Task SinAprobacionPosteriorALaRadicacion_SePermite(string estado, string fecha)
    {
        Responde(Vehiculo(placa: "", solicitudes: [Solicitud(estado, fecha)]));

        (await CheckAsync(Matricula())).Should().Be(RuntCheckOutcome.NotRegistered);
    }

    [Fact]
    public async Task HistorialOculto_SinPlaca_SePermite()
    {
        Responde(Vehiculo(placa: "", mostrar: "NO"));

        (await CheckAsync(Matricula())).Should().Be(RuntCheckOutcome.NotRegistered);
    }

    [Theory]
    [InlineData(RuntRawOutcome.Found, RuntCheckOutcome.AlreadyRegistered)]
    [InlineData(RuntRawOutcome.NotFound, RuntCheckOutcome.NotRegistered)]
    [InlineData(RuntRawOutcome.Error, RuntCheckOutcome.Error)]
    public async Task Matricula_ConPlacaEnRuntSinHistorial_DesempataPorPropietario(
        RuntRawOutcome desempate, RuntCheckOutcome esperado)
    {
        _client.ConsultAsync(Arg.Any<string>(), Arg.Is<RuntRawQuery>(q => q.Vin != null), Arg.Any<CancellationToken>())
            .Returns(Vehiculo(placa: "ABC123"));
        _client.ConsultAsync(Arg.Any<string>(), Arg.Is<RuntRawQuery>(q => q.Plate == "ABC123"), Arg.Any<CancellationToken>())
            .Returns(desempate switch
            {
                RuntRawOutcome.Found => Vehiculo(placa: "ABC123"),
                RuntRawOutcome.NotFound => new RuntRawQueryResult(RuntRawOutcome.NotFound, null, "no es propietario"),
                _ => RuntRawQueryResult.Error("timeout"),
            });

        (await CheckAsync(Matricula(plate: "ABC123"))).Should().Be(esperado);
    }

    // ── Traspaso: dos consultas ──────────────────────────────────────────────

    [Fact]
    public async Task Traspaso_VendedorSigueSiendoElPropietario_SePermite()
    {
        PorDocumento(Vendedor, Vehiculo(placa: "ABC123"));
        PorDocumento(Comprador, new RuntRawQueryResult(RuntRawOutcome.NotFound, null, "no es propietario"));

        (await CheckAsync(Traspaso())).Should().Be(RuntCheckOutcome.NotRegistered);
    }

    [Fact]
    public async Task Traspaso_SoloElCompradorResponde_SeBloquea()
    {
        PorDocumento(Comprador, Vehiculo(placa: "ABC123"));
        PorDocumento(Vendedor, new RuntRawQueryResult(RuntRawOutcome.NotFound, null, "no es propietario"));

        (await CheckAsync(Traspaso())).Should().Be(RuntCheckOutcome.AlreadyRegistered);
    }

    [Theory]
    [InlineData(true, false, false, "el documento del vendedor")]
    [InlineData(false, true, false, "el documento del comprador")]
    [InlineData(false, false, true, "la placa")]
    [InlineData(true, true, false, "el documento del vendedor y el documento del comprador")]
    public async Task Traspaso_SinDatosDelPlan_DatosIncompletos_SinConsultar(
        bool sinVendedor, bool sinComprador, bool sinPlaca, string falta)
    {
        var tramite = Traspaso();
        tramite = tramite with
        {
            Seller = sinVendedor ? null : tramite.Seller,
            Buyer = sinComprador ? null : tramite.Buyer,
            Plate = sinPlaca ? null : tramite.Plate,
        };

        var result = await FullCheckAsync(tramite);

        result.Should().Be(new RuntCheckResult(RuntCheckOutcome.IncompleteData, falta));
        await NoConsultoAsync();
    }

    [Fact]
    public async Task OtroTramite_SinPlaca_DatosIncompletos()
    {
        var result = await FullCheckAsync(
            Matricula() with { ProcedureTypeCode = "TRASPASO_STANDARD", Family = ProcedureFamily.Otros });

        result.Should().Be(new RuntCheckResult(RuntCheckOutcome.IncompleteData, "la placa"));
        await NoConsultoAsync();
    }

    // ── Errores y casos sin consulta ─────────────────────────────────────────

    [Fact]
    public async Task ErrorDelProveedor_SigueSiendoError()
    {
        Responde(RuntRawQueryResult.Error("timeout"));

        (await CheckAsync(Matricula())).Should().Be(RuntCheckOutcome.Error);
    }

    [Fact]
    public async Task ExcepcionDelProveedor_Error()
    {
        _client.ConsultAsync(Arg.Any<string>(), Arg.Any<RuntRawQuery>(), Arg.Any<CancellationToken>())
            .Returns<Task<RuntRawQueryResult>>(_ => throw new HttpRequestException("caído"));

        (await CheckAsync(Matricula())).Should().Be(RuntCheckOutcome.Error);
    }

    [Fact]
    public async Task TipoSinEquivalenteRunt_SePermite_SinConsultar()
    {
        (await CheckAsync(Matricula() with { ProcedureTypeCode = "BLINDAJE", Family = ProcedureFamily.Otros }))
            .Should().Be(RuntCheckOutcome.NotRegistered);

        await NoConsultoAsync();
    }

    [Fact]
    public async Task YaConfirmadoPorLaCorrida_SeBloquea_SinConsultar()
    {
        (await CheckAsync(Matricula() with { RuntConfirmedAt = Radicado })).Should().Be(RuntCheckOutcome.AlreadyRegistered);

        await NoConsultoAsync();
    }

    // ── Soporte ──────────────────────────────────────────────────────────────

    private async Task<RuntCheckOutcome> CheckAsync(RuntConfirmationCandidate candidate) =>
        (await FullCheckAsync(candidate)).Outcome;

    private Task<RuntCheckResult> FullCheckAsync(RuntConfirmationCandidate candidate)
    {
        _store.GetCandidateAsync(candidate.InstanceId, Arg.Any<CancellationToken>()).Returns(candidate);
        var checker = new RuntReturnRequestChecker(_client, _settings, _store, NullLogger<RuntReturnRequestChecker>.Instance);
        return checker.CheckAsync(
            new ProcedureInstance { Id = candidate.InstanceId, TenantId = candidate.TenantId, ReferenceNumber = candidate.ReferenceNumber }, Ct);
    }

    private async Task NoConsultoAsync() =>
        await _client.DidNotReceive().ConsultAsync(Arg.Any<string>(), Arg.Any<RuntRawQuery>(), Arg.Any<CancellationToken>());

    private void Responde(RuntRawQueryResult result) =>
        _client.ConsultAsync(Arg.Any<string>(), Arg.Any<RuntRawQuery>(), Arg.Any<CancellationToken>()).Returns(result);

    private void PorDocumento(RuntDocument document, RuntRawQueryResult result) =>
        _client.ConsultAsync(Arg.Any<string>(), Arg.Is<RuntRawQuery>(q => q.Document == document), Arg.Any<CancellationToken>())
            .Returns(result);

    private static RuntConfirmationCandidate Matricula(string? plate = null) => new(
        Guid.NewGuid(), Guid.NewGuid(), "IT15121", "MATRICULA_NUEVA", ProcedureFamily.Matriculas,
        Vin: "SINTVIN0000015121", Plate: plate, SubmittedAt: Radicado, ApprovedAt: null, CreatedAt: Radicado.AddDays(-20),
        TransitOfficeName: null, Owner: null, Seller: null, Buyer: Comprador,
        RuntAttempts: 0, RuntConfirmedAt: null, RuntFlag: null);

    private static RuntConfirmationCandidate Traspaso() => Matricula(plate: "ABC123") with
    {
        ProcedureTypeCode = "TRASPASO_STANDARD",
        Family = ProcedureFamily.Traspaso,
        Seller = Vendedor,
    };

    private static object Solicitud(string estado, string fecha) => new
    {
        noSolicitud = "1",
        fechaSolicitud = $"{fecha}T10:00:00.000-05:00",
        estado,
        tramitesRealizados = "TRÁMITE MATRICULA INICIAL, ",
        entidad = "ORGANISMO SINTÉTICO",
    };

    private static RuntRawQueryResult Vehiculo(string placa, string mostrar = "SI", object[]? solicitudes = null) =>
        new(
            RuntRawOutcome.Found,
            JsonSerializer.Serialize(new
            {
                ok = true,
                data = new
                {
                    vehiculo = new
                    {
                        placa,
                        vin = "SINTVIN0000015121",
                        estadoAutomotor = "REGISTRADO",
                        organismoTransito = (string?)null,
                        fechaRegistro = (string?)null,
                        mostrarSolicitudes = mostrar,
                    },
                    solicitudes = solicitudes ?? [],
                },
            }),
            null);
}
