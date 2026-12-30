using System.Text.Json;
using System.Text.Json.Nodes;
using Flit.Tramites.Application.UseCases.Cotizacion;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Cotizacion;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.Cotizacion;

/// <summary>
/// HU #15312 — registrar la factura del organismo y leer el historial, sin base de datos. Uso de ejemplo:
/// <c>await handler.HandleAsync(tramiteId, tenantId, actorId, new(quoteId, null, monto), ct)</c>.
/// </summary>
public sealed class ConciliacionCotizacionTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly Guid Vigente = Guid.Parse("0e000000-0000-7000-8000-000000000001");
    private static readonly Guid Anterior = Guid.Parse("0e000000-0000-7000-8000-000000000002");

    private readonly ConciliacionesEnMemoria _guardadas = new();
    private readonly LogCapturado _log = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<(ReconciliationHistoryDto? Historial, string? Error)> ConciliarAsync(string cuerpo) =>
        new ConciliarCotizacionHandler(
            _guardadas, new RelojDeCotizacion(CotizacionDobles.Ahora), _log.Para<ConciliarCotizacionHandler>())
            .HandleAsync(
                CotizacionDobles.Tramite, CotizacionDobles.Empresa, EscenarioCotizacion.Usuario,
                JsonSerializer.Deserialize<ConciliarCotizacionRequest>(cuerpo, Web), Ct);

    private Task<(ReconciliationHistoryDto? Historial, string? Error)> ListarAsync() =>
        new ListarConciliacionesHandler(_guardadas).HandleAsync(CotizacionDobles.Tramite, CotizacionDobles.Empresa, Ct);

    private static ConciliacionRegistrada Registrada(Guid cotizacion, long factura, bool vigente = true, string? autor = "Super Uno") => new(
        new ProcedureInstanceQuoteReconciliation
        {
            Id = Guid.CreateVersion7(),
            TenantId = CotizacionDobles.Empresa,
            ProcedureInstanceId = CotizacionDobles.Tramite,
            QuoteId = cotizacion,
            InvoiceAmountCop = factura,
            QuotedOrganismAmountCop = 300,
            DifferenceCop = factura - 300,
            IsCurrent = vigente,
            ReconciledAt = CotizacionDobles.Ahora,
            ReconciledBy = EscenarioCotizacion.Usuario,
        },
        autor);

    [Fact]
    public async Task HU15312_AC1_RegistraConLosDatosDelServidor_YDevuelveElHistorial()
    {
        var anterior = Guid.NewGuid();

        var (historial, error) = await ConciliarAsync(
            $$"""
            { "quoteId": "{{Vigente}}", "currentReconciliationId": "{{anterior}}", "invoiceAmountCop": 350,
              "differenceCop": 9, "quotedOrganismAmountCop": 9, "reconciledAt": "2020-01-01T00:00:00Z", "note": "x", "tenantId": "{{anterior}}" }
            """);

        error.Should().BeNull();
        historial!.ProcedureInstanceId.Should().Be(CotizacionDobles.Tramite);
        var factura = _guardadas.Recibidas.Should().ContainSingle().Subject;
        factura.Id.Should().NotBeEmpty();
        factura.Should().Be(new FacturaDelOrganismo(
            factura.Id, CotizacionDobles.Empresa, CotizacionDobles.Tramite, Vigente, anterior, 350, EscenarioCotizacion.Usuario, CotizacionDobles.Ahora));
        _log.Texto.Should().Contain(EscenarioCotizacion.Usuario.ToString()).And.Contain(factura.Id.ToString()).And.NotContain("350");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("1.0")]
    [InlineData("1000000000000")]
    [InlineData("1e30")]
    [InlineData("\"350\"")]
    [InlineData("null")]
    [InlineData("[]")]
    public async Task SG13_MontoInvalido_NoLlegaALaBase(string monto)
    {
        (await ConciliarAsync($$"""{ "quoteId": "{{Vigente}}", "invoiceAmountCop": {{monto}} }""")).Should().Be(((ReconciliationHistoryDto?)null, "monto_invalido"));
        _guardadas.Recibidas.Should().BeEmpty();
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    public async Task SG13_SinCuerpoOSinMonto_EsMontoInvalido(string cuerpo)
    {
        (await ConciliarAsync(cuerpo)).Error.Should().Be("monto_invalido");
        _guardadas.Recibidas.Should().BeEmpty();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(999_999_999_999)]
    public async Task SG13_LosExtremosSonValidos(long monto)
    {
        (await ConciliarAsync($$"""{ "invoiceAmountCop": {{monto}} }""")).Error.Should().BeNull();
        _guardadas.Recibidas.Should().ContainSingle().Which.ValorCop.Should().Be(monto);
    }

    [Theory]
    [InlineData(ConciliacionGuardado.TramiteNoEncontrado, "tramite_no_encontrado")]
    [InlineData(ConciliacionGuardado.SoloAprobado, "conciliacion_solo_aprobado")]
    [InlineData(ConciliacionGuardado.CotizacionAusente, "cotizacion_ausente")]
    [InlineData(ConciliacionGuardado.OrganismoNoDisponible, "organismo_no_disponible")]
    [InlineData(ConciliacionGuardado.Conflicto, "conflicto_concurrencia")]
    public async Task HU15312_AC2_CadaRechazoTieneSuCodigo_YQuedaEnElRegistro(ConciliacionGuardado respuesta, string codigo)
    {
        _guardadas.Respuesta = respuesta;

        (await ConciliarAsync("""{ "invoiceAmountCop": 350 }""")).Should().Be(((ReconciliationHistoryDto?)null, codigo));

        _log.Texto.Should().Contain(codigo).And.Contain(EscenarioCotizacion.Usuario.ToString()).And.NotContain("350");
    }

    [Theory]
    [InlineData(TramiteEstado.Aprobado, true, 300L, null)]
    [InlineData(TramiteEstado.Aprobado, true, 0L, null)]
    [InlineData(TramiteEstado.Aprobado, true, null, "organismo_no_disponible")]
    [InlineData(TramiteEstado.Aprobado, false, null, "cotizacion_ausente")]
    [InlineData(TramiteEstado.Revocado, true, 300L, "conciliacion_solo_aprobado")]
    [InlineData(TramiteEstado.Borrador, false, null, "conciliacion_solo_aprobado")]
    public async Task HU15312_ElServidorDecideSiSePuedeRegistrar_YPorQueNo(string estado, bool cotizado, long? organismo, string? motivo)
    {
        _guardadas.Leidas = new(estado, cotizado ? new(Vigente, CotizacionDobles.Ahora, organismo) : null, []);

        var (historial, error) = await ListarAsync();

        error.Should().BeNull();
        historial!.CanReconcile.Should().Be(motivo is null);
        historial.BlockedReason.Should().Be(motivo);
        historial.Quote.Should().Be(cotizado ? new ReconciliationQuoteDto(Vigente, CotizacionDobles.Ahora, organismo) : null);
        historial.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task HU15312_SoloEsComparableLaDeLaCotizacionVigente_AunqueLaUltimaSeaDeOtra()
    {
        _guardadas.Leidas = new(
            TramiteEstado.Aprobado, new(Vigente, CotizacionDobles.Ahora, 300), [Registrada(Anterior, 350), Registrada(Vigente, 250, vigente: false, autor: null)]);

        var items = (await ListarAsync()).Historial!.Items;

        items.Select(i => (i.QuoteId, i.IsCurrent, i.IsComparable, i.DifferenceCop, i.ReconciledByName)).Should().Equal(
            (Anterior, true, false, 50, "Super Uno"), (Vigente, false, true, -50, null));

        _guardadas.Leidas = null;
        (await ListarAsync()).Should().Be(((ReconciliationHistoryDto?)null, "tramite_no_encontrado"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EF1_LaCotizacionLlevaLaConciliacionVigente_SinAutor(bool deEstaCotizacion)
    {
        var solicitud = CotizacionDobles.Traspaso();
        var insumos = await new CotizacionDobles().InsumosAsync(solicitud);
        var cotizacion = CotizacionSnapshot.Crear(solicitud, insumos, CotizadorCompaniaCalculator.Calcular(insumos), null);
        var conciliacion = Registrada(deEstaCotizacion ? cotizacion.Id : Anterior, 350).Datos;

        var dto = CotizacionSnapshot.Proyectar(new CotizacionDelTramite(TramiteEstado.Aprobado, cotizacion, null, null, conciliacion));

        JsonNode.DeepEquals(
            JsonSerializer.SerializeToNode(dto.Reconciliation, Web),
            JsonNode.Parse(
                $$"""
                { "id": "{{conciliacion.Id}}", "invoiceAmountCop": 350, "quotedOrganismAmountCop": 300, "differenceCop": 50,
                  "reconciledAt": "2026-06-15T15:00:00+00:00", "isComparable": {{(deEstaCotizacion ? "true" : "false")}} }
                """)).Should().BeTrue();
        dto.TotalCop.Should().Be(cotizacion.TotalCop, "la factura nunca reemplaza el total");
        CotizacionSnapshot.Proyectar(new CotizacionDelTramite(TramiteEstado.Aprobado, cotizacion, null, null)).Reconciliation.Should().BeNull();
    }

    private sealed class ConciliacionesEnMemoria : IProcedureInstanceQuoteReconciliationRepository
    {
        public List<FacturaDelOrganismo> Recibidas { get; } = [];
        public ConciliacionGuardado Respuesta { get; set; } = ConciliacionGuardado.Guardada;
        public ConciliacionesDelTramite? Leidas { get; set; } = new(TramiteEstado.Aprobado, new(Vigente, CotizacionDobles.Ahora, 300), []);

        public Task<ConciliacionesDelTramite?> GetHistoryAsync(Guid procedureInstanceId, Guid tenantId, CancellationToken ct) => Task.FromResult(Leidas);

        public Task<(ConciliacionGuardado Resultado, ConciliacionesDelTramite? Historial)> SaveAsync(FacturaDelOrganismo factura, CancellationToken ct)
        {
            Recibidas.Add(factura);
            return Task.FromResult((Respuesta, Respuesta == ConciliacionGuardado.Guardada ? Leidas : null));
        }
    }
}
