namespace Flit.Tramites.Domain.Tramites.Cotizacion;

/// <summary>Resultado del motor. Los rubros van en el orden del contrato; ninguno lleva datos personales.</summary>
public sealed record CotizacionCalculada
{
    /// <summary>Año de America/Bogota del instante de la cotización.</summary>
    public required int AnioTarifas { get; init; }

    public required IReadOnlyList<CotizacionRubro> Rubros { get; init; }

    /// <summary>Venta al peso; 0 es un valor registrado, null es que no hay.</summary>
    public required long? VentaCop { get; init; }

    /// <summary>Avalúo de Fasecolda; null si no hay uno usable.</summary>
    public required long? AvaluoCop { get; init; }

    /// <summary>Solo informa: no impide guardar Datos comerciales.</summary>
    public required bool VentaMenorAlAvaluo { get; init; }

    /// <summary>Desglose de la fila usada; vacío si el organismo no se calculó.</summary>
    public required IReadOnlyList<CotizacionConceptoOrganismo> DesgloseOrganismo { get; init; }
}

/// <param name="ValorCop">Solo con <see cref="CotizacionEstados.Calculado"/>.</param>
/// <param name="Motivo">De <see cref="CotizacionMotivos"/>; null solo si está calculado.</param>
/// <param name="ReferenciaId">Fila de tarifa usada. Se guarda y no se devuelve por la API.</param>
public sealed record CotizacionRubro(
    string Concepto,
    string Grupo,
    string Etiqueta,
    string Fuente,
    string Estado,
    long? ValorCop,
    string? Motivo,
    string? Aviso,
    Guid? ReferenciaId);
