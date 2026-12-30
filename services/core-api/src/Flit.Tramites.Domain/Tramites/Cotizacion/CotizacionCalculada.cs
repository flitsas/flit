namespace Flit.Tramites.Domain.Tramites.Cotizacion;

/// <summary>
/// Resultado del motor. Siempre trae los cinco rubros, en el orden del contrato. Solo <see cref="Comparendos"/> lleva
/// números de comparendo; todo lo demás se puede auditar.
/// </summary>
public sealed record CotizacionCalculada
{
    /// <summary>Año de America/Bogota del instante de la cotización.</summary>
    public required int AnioTarifas { get; init; }

    public required IReadOnlyList<CotizacionRubro> Rubros { get; init; }

    /// <summary>Suma de los rubros calculados; 0 si ninguno lo está.</summary>
    public required long TotalCop { get; init; }

    /// <summary>Venta al peso; 0 es un valor registrado, null es que no hay.</summary>
    public required long? VentaCop { get; init; }

    /// <summary>Avalúo de Fasecolda; null si no hay uno usable.</summary>
    public required long? AvaluoCop { get; init; }

    /// <summary>Solo informa: no impide guardar Datos comerciales.</summary>
    public required bool VentaMenorAlAvaluo { get; init; }

    /// <summary>Desglose de la fila usada; vacío si el organismo no se calculó.</summary>
    public required IReadOnlyList<CotizacionConceptoOrganismo> DesgloseOrganismo { get; init; }

    public required CotizacionMatriz? Matriz { get; init; }

    /// <summary>De la clase cotizada o sin clase; no suman.</summary>
    public required IReadOnlyList<CotizacionCobroAdicional> CobrosAdicionales { get; init; }

    /// <summary>Aviso: no suma.</summary>
    public required bool CobraImpuestoOSemaforizacion { get; init; }

    /// <summary>Advierte; no bloquea la radicación.</summary>
    public required bool TieneComparendos { get; init; }

    /// <summary>Vehículo, comprador y vendedor, en ese orden.</summary>
    public required IReadOnlyList<CotizacionFuenteComparendos> FuentesComparendos { get; init; }

    /// <summary>
    /// Sin repetir. También trae los encontrados cuando el rubro quedó No disponible.
    /// </summary>
    public required IReadOnlyList<CotizacionComparendo> Comparendos { get; init; }
}

/// <param name="Tipo">De <see cref="CotizacionFuentesComparendos"/>.</param>
/// <param name="Motivo">Null solo si respondió.</param>
/// <param name="Cantidad">
/// Comparendos de esta fuente, aunque otra también los traiga. Null si falló, no se consultó o no dijo cuáles son.
/// </param>
/// <param name="ValorCop">Suma de esos comparendos; null también si alguno viene sin valor.</param>
public sealed record CotizacionFuenteComparendos(string Tipo, string Estado, string? Motivo, int? Cantidad, long? ValorCop);

/// <param name="Numero">Normalizado; null si no tiene o no es usable.</param>
/// <param name="ValorCop">El mayor que reportó una fuente; null si ninguna dio un valor válido, nunca 0.</param>
/// <param name="Fuente">La primera que lo reportó.</param>
public sealed record CotizacionComparendo(string? Numero, long? ValorCop, string Fuente)
{
    /// <summary>Sin el número, para que no llegue a un log.</summary>
    public override string ToString() => nameof(CotizacionComparendo);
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
