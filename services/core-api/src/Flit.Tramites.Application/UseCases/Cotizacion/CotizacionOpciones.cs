namespace Flit.Tramites.Application.UseCases.Cotizacion;

/// <summary>Sección <c>Cotizacion</c>. Application la recibe ya resuelta.</summary>
public sealed class CotizacionOpciones
{
    public const string SectionName = "Cotizacion";

    /// <summary>
    /// Enciende cotizar y recotizar. Apagada por omisión: desplegar no la enciende (CG-1). Leer no depende de ella.
    /// </summary>
    public bool Habilitada { get; set; }

    /// <summary>Lo mismo para el simulador del Super Admin (HU #15310).</summary>
    public bool SimuladorHabilitado { get; set; }

    /// <summary>
    /// Deja sumar datos de consultas simuladas, con aviso. Solo para DEV y QA: por omisión no suman (CF-3).
    /// </summary>
    public bool PermitirSimulado { get; set; }

    public CotizacionTiempos Tiempos { get; set; } = new();

    public CotizacionLimites Limites { get; set; } = new();
}

/// <summary>Topes de <see cref="ICotizacionLimitador"/> (SF-14), por réplica.</summary>
public sealed class CotizacionLimites
{
    public int PorTramiteHora { get; set; } = 10;

    /// <summary>Simulaciones de un usuario en una hora: sin trámite de por medio, frena consultar personas en serie (CG-3).</summary>
    public int SimulacionesPorUsuarioHora { get; set; } = 30;

    public int PorUsuarioMinuto { get; set; } = 10;

    public int EnCursoPorUsuario { get; set; } = 2;

    public int EnCursoPorEmpresa { get; set; } = 10;

    public int EnCursoPorProceso { get; set; } = 20;

    public bool Validos =>
        new[] { PorTramiteHora, SimulacionesPorUsuarioHora, PorUsuarioMinuto, EnCursoPorUsuario, EnCursoPorEmpresa, EnCursoPorProceso }.All(t => t > 0);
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
