using Flit.Tramites.Application.UseCases.Avaluos;
using Flit.Tramites.Domain.Enums;

namespace Flit.Tramites.Domain.Tramites.Cotizacion;

/// <summary>
/// Todo lo que necesita <see cref="CotizadorCompaniaCalculator"/>, ya consultado y leído (lo llena la HU #15301).
/// No lleva placa, VIN, nombres ni números de documento. Un dato que falta se deja null; nunca se cambia por 0.
/// </summary>
public sealed record CotizacionInsumos
{
    /// <summary>Instante de la cotización: el mismo con que se eligió el año de las tarifas.</summary>
    public required DateTimeOffset QuotedAt { get; init; }

    /// <summary>
    /// Año con que se leyeron todas las tarifas. Debe ser <see cref="CotizadorCompaniaCalculator.AnioTarifario"/>
    /// de <see cref="QuotedAt"/>.
    /// </summary>
    public required int AnioTarifas { get; init; }

    public required ProcedureFamily Familia { get; init; }

    /// <summary>Clase que devolvió el RUNT en esta consulta; vacía si no la trajo.</summary>
    public required string? ClaseRunt { get; init; }

    /// <summary>Clase canónica usable del mapeo; null si no hay mapeo.</summary>
    public required Guid? ClaseCanonicaId { get; init; }

    public required CotizacionOrganismo Organismo { get; init; }

    /// <summary>
    /// Alguno de los vendedores es persona natural; null si no hay vendedor. Decide la retención, no los comparendos.
    /// </summary>
    public required bool? VendedorNatural { get; init; }

    /// <summary>Valor de venta tal como está en Datos comerciales; null si no se ha registrado.</summary>
    public required decimal? ValorVenta { get; init; }

    /// <summary>
    /// <c>SuggestedCommercialValue.Sources</c> completo; vacía si no se consultó o la consulta falló. La calculadora
    /// solo usa Fasecolda: no pasar <c>Sugerido</c>, que puede venir de otra fuente.
    /// </summary>
    public required IReadOnlyList<AvaluoResult> Avaluos { get; init; }

    /// <summary>Tipo de trámite cotizado; solo marca la celda usada de la matriz.</summary>
    public required Guid TipoTramiteId { get; init; }

    /// <summary>Tarifa de la empresa del trámite para el año y el tipo; null si no la tiene. 0 es «sin costo».</summary>
    public required CotizacionTarifa? ServicioFlit { get; init; }

    public required CotizacionSoat Soat { get; init; }

    public required CotizacionComparendosInsumo Comparendos { get; init; }

    /// <summary><c>ConsultationResult.Simulado</c> de la consulta del vehículo.</summary>
    public required bool VehiculoSimulado { get; init; }

    /// <summary><c>Cotizacion:PermitirSimulado</c>; false por omisión (CF-3).</summary>
    public bool PermitirSimulado { get; init; }

    /// <summary>
    /// Se cotiza sin trámite (HU #15310): un dato que nadie pidió es «no informado», no un vendedor o un comprador que
    /// falta. No tiene que ver con <see cref="VehiculoSimulado"/>, que son datos de prueba.
    /// </summary>
    public bool EsSimulacion { get; init; }
}

public sealed record CotizacionOrganismo
{
    /// <summary>Organismo resuelto y habilitado; null si no se identificó o no está habilitado.</summary>
    public required Guid? Id { get; init; }

    /// <summary>Con <see cref="Id"/> null: el organismo del RUNT está en el catálogo, pero la empresa no lo tiene.</summary>
    public bool NoHabilitado { get; init; }

    /// <summary>Existe la cabecera del año en el tarifario.</summary>
    public required bool AnioExiste { get; init; }

    /// <summary>Fila base cotizable del tipo, clase, organismo y año; null si no hay.</summary>
    public required CotizacionFilaOrganismo? Fila { get; init; }

    /// <summary>Marca del organismo y año. Es un aviso: no suma.</summary>
    public bool CobraImpuestoOSemaforizacion { get; init; }

    /// <summary>Cobros vigentes del organismo y año. Son avisos: no suman (D-3).</summary>
    public IReadOnlyList<CotizacionCobroAdicional> CobrosAdicionales { get; init; } = [];

    /// <summary>Tipos activos con alguna fila cotizable del organismo y año; null si no hay.</summary>
    public CotizacionMatriz? Matriz { get; init; }
}

/// <param name="TotalCop">TOTAL de la fila; null o 0 no cotiza.</param>
/// <param name="PorRevisar">CONTROL = <c>REVISAR</c>: cotiza con aviso (D-11).</param>
public sealed record CotizacionFilaOrganismo(
    Guid Id,
    long? TotalCop,
    bool PorRevisar,
    IReadOnlyList<CotizacionConceptoOrganismo> Desglose);

public sealed record CotizacionConceptoOrganismo(string Concepto, long? ValorCop);

/// <param name="ClaseId">Null = el cobro vale para cualquier clase.</param>
public sealed record CotizacionCobroAdicional(
    string Concepto,
    string? Aplica,
    string? TextoTramites,
    Guid? ClaseId,
    string TipoValor,
    long? ValorCop,
    decimal? Tasa);

public sealed record CotizacionMatriz(
    IReadOnlyList<CotizacionMatrizClase> Clases,
    IReadOnlyList<CotizacionMatrizFila> Filas);

public sealed record CotizacionMatrizClase(Guid Id, string Codigo, string Nombre);

public sealed record CotizacionMatrizFila(Guid TipoTramiteId, string Nombre, IReadOnlyList<CotizacionMatrizCelda> Celdas);

/// <param name="Usada">La pone la calculadora; el valor de entrada se ignora.</param>
public sealed record CotizacionMatrizCelda(Guid ClaseId, long TotalCop, bool Usada = false);

/// <param name="Id">Fila de tarifa usada, si se conoce.</param>
public sealed record CotizacionTarifa(long ValorCop, Guid? Id = null);

public sealed record CotizacionSoat
{
    /// <summary><c>Status</c> del check <c>soat</c> del RUNT; null si no vino o si es «fail» sin decir que está vencido.</summary>
    public required string? EstadoCheck { get; init; }

    /// <summary>El RUNT trae al menos un SOAT. Un proveedor responde <c>fail</c> también cuando no hay ninguno.</summary>
    public required bool TieneRegistro { get; init; }

    /// <summary>Búsqueda de la prima con <see cref="CilindrajeSoat.Leer"/>; solo cuenta si el SOAT está vencido.</summary>
    public required CotizacionSoatTarifaEstado EstadoTarifa { get; init; }

    /// <summary>Solo con <see cref="CotizacionSoatTarifaEstado.Disponible"/>.</summary>
    public CotizacionTarifa? Tarifa { get; init; }
}

/// <summary>Los mismos casos de <c>SoatTariffLookupStatus</c>, que este proyecto no puede referenciar.</summary>
public enum CotizacionSoatTarifaEstado
{
    SinCilindraje,
    SinTramo,
    SinTarifa,
    Disponible,
}

public sealed record CotizacionComparendosInsumo
{
    /// <summary>La empresa y el organismo tienen inhabilitados los comparendos: no se consultó a nadie (CF-8).</summary>
    public required bool Inhabilitados { get; init; }

    /// <summary>Hay placa para consultar el vehículo.</summary>
    public required bool TienePlaca { get; init; }

    /// <summary>Personas distintas que se debían consultar. Si falta la consulta de una, la fuente falla.</summary>
    public required int Compradores { get; init; }

    /// <summary>Como <see cref="Compradores"/>; 0 = la fuente no aplica.</summary>
    public required int Vendedores { get; init; }

    /// <summary>
    /// Una por consulta hecha, también si falló. Una persona repetida en dos roles es una sola consulta con ambos:
    /// si se duplicara, sus comparendos sin número sumarían dos veces.
    /// </summary>
    public required IReadOnlyList<ComparendosConsulta> Consultas { get; init; }
}

/// <param name="EstadoMultas">
/// <c>Status</c> del check <c>multas</c>, tal cual; null si no vino, hubo excepción o se agotó el tiempo. Cualquier
/// valor distinto de <c>ok</c> y <c>warn</c> cuenta como consulta fallida.
/// </param>
/// <param name="Comparendos"><c>Details</c> de ese check; null si no vino. No incluye acuerdos de pago.</param>
public sealed record ComparendosConsulta(
    IReadOnlyList<ComparendosRol> Roles,
    string? EstadoMultas,
    bool Simulada,
    IReadOnlyList<ComparendoReportado>? Comparendos);

public enum ComparendosRol
{
    Vehiculo,
    Comprador,
    Vendedor,
}

/// <summary>Número y valor tal como los da el proveedor; null si no vienen.</summary>
public sealed record ComparendoReportado(string? Numero, decimal? Valor)
{
    /// <summary>Sin el número, para que no llegue a un log.</summary>
    public override string ToString() => nameof(ComparendoReportado);
}
