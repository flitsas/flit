using Flit.Tramites.Application.UseCases.Avaluos;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Tramites.Cotizacion;

namespace Flit.Tramites.Domain.Tests.Cotizacion;

/// <summary>Traspaso completo de 2026: cada prueba cambia solo el insumo que le interesa.</summary>
internal static class CotizacionInsumosDePrueba
{
    public static readonly Guid Clase = Guid.Parse("0a000000-0000-7000-8000-000000000001");
    public static readonly Guid Organismo = Guid.Parse("0a000000-0000-7000-8000-000000000002");
    public static readonly Guid FilaOrganismo = Guid.Parse("0a000000-0000-7000-8000-000000000003");
    public static readonly Guid TipoTramite = Guid.Parse("0a000000-0000-7000-8000-000000000004");
    public static readonly Guid TarifaServicio = Guid.Parse("0a000000-0000-7000-8000-000000000005");
    public static readonly Guid TarifaSoat = Guid.Parse("0a000000-0000-7000-8000-000000000006");

    public static CotizacionInsumos Traspaso() => new()
    {
        QuotedAt = new DateTimeOffset(2026, 6, 15, 15, 0, 0, TimeSpan.Zero),
        AnioTarifas = 2026,
        Familia = ProcedureFamily.Traspaso,
        ClaseRunt = "AUTOMOVIL",
        ClaseCanonicaId = Clase,
        Organismo = new CotizacionOrganismo { Id = Organismo, AnioExiste = true, Fila = Fila(350_000) },
        VendedorNatural = true,
        ValorVenta = 40_000_000m,
        Avaluos = Fasecolda(50_000_000),
        VehiculoSimulado = false,
        TipoTramiteId = TipoTramite,
        ServicioFlit = new CotizacionTarifa(80_000, TarifaServicio),
        Soat = SoatVencido(300_000),
        Comparendos = Multas(
            Consulta(ComparendosRol.Vehiculo, "ok"),
            Consulta(ComparendosRol.Comprador, "ok"),
            Consulta(ComparendosRol.Vendedor, "ok")),
    };

    public static CotizacionSoat SoatVencido(long prima) => new()
    {
        EstadoCheck = "fail",
        TieneRegistro = true,
        EstadoTarifa = CotizacionSoatTarifaEstado.Disponible,
        Tarifa = new CotizacionTarifa(prima, TarifaSoat),
    };

    public static CotizacionComparendosInsumo Multas(params ComparendosConsulta[] consultas) =>
        new() { Inhabilitados = false, TienePlaca = true, Compradores = 1, Vendedores = 1, Consultas = consultas };

    public static ComparendosConsulta Consulta(ComparendosRol rol, string? estado, params ComparendoReportado[] comparendos) =>
        new([rol], estado, Simulada: false, comparendos);

    public static CotizacionFilaOrganismo Fila(long? total, bool porRevisar = false) =>
        new(FilaOrganismo, total, porRevisar, [new CotizacionConceptoOrganismo("Derechos", total)]);

    public static IReadOnlyList<AvaluoResult> Fasecolda(long valor) => [AvaluoResult.Ok("fasecolda", valor)];

    public static CotizacionRubro Rubro(this CotizacionCalculada cotizacion, string concepto) =>
        cotizacion.Rubros.Single(r => r.Concepto == concepto);

    public static CotizacionRubro Rubro(this CotizacionInsumos insumos, string concepto) =>
        CotizadorCompaniaCalculator.Calcular(insumos).Rubro(concepto);
}
