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

    /// <summary>Tipo de documento de cada vendedor, uno por actor. Vacía = trámite sin vendedor.</summary>
    public required IReadOnlyList<string?> TiposDocumentoVendedores { get; init; }

    /// <summary>Valor de venta tal como está en Datos comerciales; null si no se ha registrado.</summary>
    public required decimal? ValorVenta { get; init; }

    /// <summary>
    /// <c>SuggestedCommercialValue.Sources</c> completo; vacía si no se consultó o la consulta falló. La calculadora
    /// solo usa Fasecolda: no pasar <c>Sugerido</c>, que puede venir de otra fuente.
    /// </summary>
    public required IReadOnlyList<AvaluoResult> Avaluos { get; init; }

    /// <summary><c>ConsultationResult.Simulado</c> de la consulta del vehículo.</summary>
    public required bool VehiculoSimulado { get; init; }

    /// <summary><c>Cotizacion:PermitirSimulado</c>; false por omisión (CF-3).</summary>
    public bool PermitirSimulado { get; init; }
}

public sealed record CotizacionOrganismo
{
    /// <summary>Organismo resuelto y habilitado; null si no se identificó o no está habilitado.</summary>
    public required Guid? Id { get; init; }

    /// <summary>Existe la cabecera del año en el tarifario.</summary>
    public required bool AnioExiste { get; init; }

    /// <summary>Fila base cotizable del tipo, clase, organismo y año; null si no hay.</summary>
    public required CotizacionFilaOrganismo? Fila { get; init; }
}

/// <param name="TotalCop">TOTAL de la fila; null o 0 no cotiza.</param>
/// <param name="PorRevisar">CONTROL = <c>REVISAR</c>: cotiza con aviso (D-11).</param>
public sealed record CotizacionFilaOrganismo(
    Guid Id,
    long? TotalCop,
    bool PorRevisar,
    IReadOnlyList<CotizacionConceptoOrganismo> Desglose);

public sealed record CotizacionConceptoOrganismo(string Concepto, long? ValorCop);
