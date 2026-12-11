namespace Flit.Impuestos.Domain.Libro;

/// <summary>Estado de una obligación del libro mayor (HU #14959 D.2; CHECK de <c>obligaciones_fiscales.estado</c>).</summary>
/// <example><code>o.Estado == EstadosObligacion.Pagada</code></example>
public static class EstadosObligacion
{
    public const string Abierta = "ABIERTA";
    public const string Pagada = "PAGADA";
    public const string SinObligacion = "SIN_OBLIGACION";
    public const string Indeterminada = "INDETERMINADA";
    public const string NoLiquidable = "NO_LIQUIDABLE";

    public static IReadOnlyList<string> Todos { get; } = [Abierta, Pagada, SinObligacion, Indeterminada, NoLiquidable];
}

/// <summary>Regla que cerró la obligación (D.3, D18, D1).</summary>
/// <example><code>o.CierreRegla == ReglasCierre.DesapareceConDeuda</code></example>
public static class ReglasCierre
{
    public const string PazYSalvo = "PAZ_Y_SALVO";
    public const string DesapareceConDeuda = "DESAPARECE_CON_DEUDA";
    public const string SinObligacion = "SIN_OBLIGACION";
    public const string PrescripcionProbable = "PRESCRIPCION_PROBABLE";
    public const string Traslado = "TRASLADO";
    public const string PagoManual = "PAGO_MANUAL";
    public const string PagoPortal = "PAGO_PORTAL";

    public static IReadOnlyList<string> Todas { get; } = [PazYSalvo, DesapareceConDeuda, SinObligacion, PrescripcionProbable, Traslado, PagoManual, PagoPortal];
}

/// <summary>Fuente del valor pagado (D1): inferido, informado por el portal o registrado a mano (manual o importación).</summary>
/// <example><code>FuentesPago.EsRegistrada(FuentesPago.Importacion); // true</code></example>
public static class FuentesPago
{
    public const string Inferido = "INFERIDO";
    public const string Portal = "PORTAL";
    public const string Manual = "MANUAL";
    public const string Importacion = "IMPORTACION";

    public static IReadOnlyList<string> Todas { get; } = [Inferido, Portal, Manual, Importacion];

    /// <summary>Informado por el portal o registrado a mano (lo contrario de inferido) para la mezcla de fuentes de los KPI.</summary>
    public static bool EsInformadaORegistrada(string? fuente) => fuente is Portal or Manual or Importacion;

    public static bool EsRegistrada(string? fuente) => fuente is Manual or Importacion;
}

/// <summary>
/// Situación temporal de una obligación ABIERTA (D.2): se calcula en la consulta con hoy (America/Bogota), la fecha límite del recibo y
/// la ventana de la compañía (D5); no se guarda.
/// </summary>
/// <example>
/// <code>
/// SituacionesObligacion.De("ABIERTA", new DateOnly(2026, 12, 20), new DateOnly(2026, 12, 10), 15); // "POR_VENCER"
/// </code>
/// </example>
public static class SituacionesObligacion
{
    public const string Vencida = "VENCIDA";
    public const string PorVencer = "POR_VENCER";
    public const string ConReciboVigente = "CON_RECIBO_VIGENTE";
    public const string SinFechaLimite = "SIN_FECHA_LIMITE";

    /// <summary>Null si la obligación no está ABIERTA.</summary>
    public static string? De(string estado, DateOnly? vencimiento, DateOnly hoy, int ventanaDias)
    {
        if (!string.Equals(estado, EstadosObligacion.Abierta, StringComparison.Ordinal))
            return null;
        if (vencimiento is not { } v)
            return SinFechaLimite;
        if (v < hoy)
            return Vencida;
        return v.DayNumber - hoy.DayNumber <= ventanaDias ? PorVencer : ConReciboVigente;
    }
}
