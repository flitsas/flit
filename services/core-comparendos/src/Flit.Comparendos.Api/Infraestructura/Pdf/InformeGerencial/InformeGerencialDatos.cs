using Flit.Comparendos.Api.Modulos.Reportes;
using Flit.Comparendos.Domain.Modelo;

namespace Flit.Comparendos.Api.Infraestructura.Pdf.InformeGerencial;

/// <summary>
/// Lo que lee el informe gerencial (Epic #14971, Feature #14974): exactamente los records que devuelve <see cref="ServicioReportes"/>
/// para la pantalla de Reportes con el mismo alcance (empresa, NIT y periodo), más el encabezado. Así el PDF y la pantalla dicen
/// las mismas cifras y los mismos hallazgos: el PDF no recalcula nada, solo redacta y dibuja.
/// </summary>
public sealed record InformeGerencialDatos(
    string Empresa,
    string? Nit,
    DateOnly Desde,
    DateOnly Hasta,
    DateTimeOffset Generado,
    ConjuntoPlantillas Conjunto,
    Kpis Kpis,
    Dinero Dinero,
    Operacion Operacion,
    ReporteDp Dp,
    IReadOnlyList<Hallazgo> Hallazgos,
    CarteraGerente Cartera,
    IReadOnlyList<MesInfraccion> Serie,
    OperacionGerente OperacionGerente,
    DpGerente DpGerente,
    VehiculosGerente Vehiculos);
