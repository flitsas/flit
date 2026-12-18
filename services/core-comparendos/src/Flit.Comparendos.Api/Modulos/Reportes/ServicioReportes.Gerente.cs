using Flit.Comparendos.Api.Modulos.Bandeja;

namespace Flit.Comparendos.Api.Modulos.Reportes;

// Reportería para el gerente (Epic #14971, GDC-17). Contrato compartido entre el backend (S1), que implementa los
// métodos, y el informe en PDF (S3), que los consume. Las formas JSON (camelCase) son las mismas que consume el frontend
// (S2). Cambiar un record o una firma es un cambio de contrato: se acuerda con la coordinadora (.trees/reporteria-CONTRATO.md).

/// <summary>A dónde lleva una cifra: la bandeja filtrada (<c>destino = "bandeja"</c>) o una pestaña de Reportes.</summary>
public sealed record EnlaceReporte(string Destino, string Ruta, IReadOnlyDictionary<string, string> Query);

/// <summary>
/// Un hallazgo de «Lo que hay que saber». <c>Tipo</c>: cobroCoactivo, plazosProximoMes, autoridadPrincipal, concentracion,
/// evitables, tendencia. <c>Gravedad</c>: alerta | info. <c>Unidad</c>: cantidad | porcentaje. Título y detalle ya vienen
/// redactados (plural correcto) para que la pantalla y el PDF digan lo mismo.
/// </summary>
public sealed record Hallazgo(string Tipo, string Gravedad, decimal Cifra, string Unidad, string Titulo, string Detalle, decimal? Valor, EnlaceReporte? Enlace);

/// <summary>Una parte de la cartera pendiente: cantidad, valor y porcentaje sobre los pendientes (null si no hay pendientes).</summary>
public sealed record ParteCartera(int Cantidad, decimal Valor, decimal? Porcentaje, EnlaceReporte? Enlace);

/// <summary>«De qué está hecha la cartera». <c>DatosAl</c>: última consulta exitosa a las fuentes de la empresa.</summary>
public sealed record CarteraGerente(int Pendientes, int Vehiculos, ParteCartera Camara, ParteCartera Evitables, ParteCartera Coactivo, decimal? PromedioPorVehiculo, DateTimeOffset? DatosAl);

/// <summary>Un mes de la serie por fecha de infracción (<c>FechaImposicion</c>), contando también lo ya pagado o resuelto.</summary>
public sealed record MesInfraccion(string Periodo, int Cantidad, decimal Valor);

/// <summary>
/// Una placa ordenada por valor pendiente. <c>EmpresaId</c> y <c>Empresa</c> (cambio de contrato autorizado tras REX) solo
/// van con «todas las empresas» (SuperAdmin), donde la misma placa puede salir una vez por empresa; con una empresa, null.
/// </summary>
public sealed record PlacaValor(string Placa, int Cantidad, int Organismos, decimal Valor, Guid? EmpresaId = null, string? Empresa = null);

/// <summary>Matriz hora × día: 7 filas (lunes a domingo) × 8 franjas de 3 horas (0, 3, …, 21). <c>SinHora</c> no entra en la matriz.</summary>
public sealed record HoraDia(IReadOnlyList<IReadOnlyList<int>> Celdas, int SinHora);

/// <summary>Lo nuevo de Reportes › Gestión. No reemplaza ninguna cifra de <see cref="Operacion"/>.</summary>
public sealed record OperacionGerente(
    IReadOnlyList<InfraccionFrecuente> InfraccionesCostosas,
    decimal? ConcentracionValor,
    Cifra SinNotificacion,
    HoraDia HoraDia);

public sealed record TipologiaAlegada(string Codigo, string Nombre, int Enviados, decimal Valor, int Favorables, int Desfavorables, decimal? TasaExito);

/// <summary>Respondidos dentro del término por organismo; <c>Clave</c> es la misma de <see cref="FilaDp"/>.</summary>
public sealed record TerminoOrganismo(string Clave, int Respondidos, int ATiempo);

public sealed record TramoEdad(string Tramo, int Cantidad);

public sealed record EdadRadicar(decimal? PromedioDias, IReadOnlyList<TramoEdad> Tramos);

/// <summary>Lo nuevo de Reportes › Derechos de petición, en el mismo periodo que <see cref="ReporteDp"/>.</summary>
public sealed record DpGerente(int Respondidos, int ATiempo, IReadOnlyList<TerminoOrganismo> PorOrganismo, IReadOnlyList<TipologiaAlegada> Tipologias, EdadRadicar Edad);

public sealed record VehiculosGerente(IReadOnlyList<PlacaValor> Placas, int Total, int Pagina);

public sealed record ComparendoFicha(Guid Id, string Numero, string? Organismo, string? Codigo, DateOnly? FechaImposicion, string EstadoLegal, bool TieneDp, bool Activo, decimal? Valor);

public sealed record FichaPlaca(
    string Placa,
    Monto Pendientes,
    int Resueltos,
    int ConDp,
    int Favorables,
    Monto Coactivo,
    int Organismos,
    DateOnly? Primera,
    DateOnly? Ultima,
    IReadOnlyList<ComparendoFicha> Comparendos,
    int Pagina,
    int Total);

/// <summary>
/// Conductor con dos o más comparendos en el periodo. <c>Ref</c> es el id de uno de sus comparendos: la bandeja lo usa con
/// <c>mismoConductorQue</c>, así el documento nunca viaja en la URL. El documento sale enmascarado y el nombre abreviado.
/// </summary>
public sealed record ConductorReincidente(Guid Ref, string? TipoDocumento, string DocumentoEnmascarado, string NombreCorto, int Cantidad, decimal Valor, string? CodigoFrecuente);

public sealed record ConductoresGerente(int SinConductor, IReadOnlyList<ConductorReincidente> Conductores);

public sealed partial class ServicioReportes
{
    /// <summary>Hasta 6 hallazgos ordenados: primero los de riesgo (coactivo, plazos), luego por valor involucrado.</summary>
    public Task<IReadOnlyList<Hallazgo>> HallazgosAsync(Alcance a, ConsultaBandeja bandeja, CancellationToken ct) =>
        CalcularHallazgosAsync(a, bandeja, ct);

    public Task<CarteraGerente> CarteraAsync(Alcance a, ConsultaBandeja bandeja, CancellationToken ct) =>
        CalcularCarteraAsync(a, bandeja, ct);

    /// <summary>Últimos 12 meses por <c>FechaImposicion</c>, agrupado en SQL.</summary>
    public Task<IReadOnlyList<MesInfraccion>> SerieInfraccionAsync(Alcance a, CancellationToken ct) =>
        CalcularSerieInfraccionAsync(a, ct);

    public Task<OperacionGerente> OperacionGerenteAsync(Alcance a, CancellationToken ct) =>
        CalcularOperacionGerenteAsync(a, ct);

    public Task<DpGerente> DpGerenteAsync(Alcance a, CancellationToken ct) =>
        CalcularDpGerenteAsync(a, ct);

    public Task<VehiculosGerente> VehiculosAsync(Alcance a, int pagina, CancellationToken ct) =>
        CalcularVehiculosAsync(a, pagina, ct);

    /// <summary>Null si la placa no tiene comparendos en el alcance.</summary>
    public Task<FichaPlaca?> FichaPlacaAsync(Alcance a, string placa, int pagina, CancellationToken ct) =>
        CalcularFichaPlacaAsync(a, placa, pagina, ct);

    public Task<ConductoresGerente> ConductoresAsync(Alcance a, CancellationToken ct) =>
        CalcularConductoresAsync(a, ct);
}
