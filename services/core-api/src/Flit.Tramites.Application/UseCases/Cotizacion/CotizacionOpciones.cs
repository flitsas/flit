namespace Flit.Tramites.Application.UseCases.Cotizacion;

/// <summary>Sección <c>Cotizacion</c>. Application la recibe ya resuelta.</summary>
public sealed class CotizacionOpciones
{
    public const string SectionName = "Cotizacion";

    /// <summary>
    /// Deja sumar datos de consultas simuladas, con aviso. Solo para DEV y QA: por omisión no suman (CF-3).
    /// </summary>
    public bool PermitirSimulado { get; set; }

    public CotizacionTiempos Tiempos { get; set; } = new();
}

/// <summary>Topes de espera a los proveedores (CF-7). El gateway corta esta ruta a los 60 s.</summary>
public sealed class CotizacionTiempos
{
    public TimeSpan Runt { get; set; } = TimeSpan.FromSeconds(25);

    public TimeSpan Avaluo { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>Para todas las consultas de comparendos juntas.</summary>
    public TimeSpan Comparendos { get; set; } = TimeSpan.FromSeconds(20);

    public TimeSpan Total { get; set; } = TimeSpan.FromSeconds(50);

    public bool Validos => new[] { Runt, Avaluo, Comparendos, Total }.All(t => t > TimeSpan.Zero && t < TimeSpan.FromMinutes(1));
}
