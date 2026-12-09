using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;

namespace Flit.Impuestos.Api.Modulos.Ejecucion;

/// <summary>
/// Freno global de la ejecución (plan §1.4, DA-5), uno por proceso:
/// <list type="bullet">
///   <item>Ritmo: balde de fichas con ráfaga <see cref="OpcionesEjecucion.Rafaga"/> y reposición de
///   <see cref="OpcionesEjecucion.TasaPorSegundo"/> por segundo. <see cref="EsperarTurnoAsync"/> espera una ficha antes de cada POST,
///   así varias placas listas salen juntas y la siguiente espera el hueco de la tasa.</item>
///   <item>Pausa: tras <see cref="OpcionesEjecucion.TransitoriosParaPausa"/> fallos transitorios seguidos (RUNT caído, «no salió»,
///   timeout o 5xx) queda <see cref="EnPausa"/> durante <see cref="OpcionesEjecucion.Pausa"/>; un éxito reinicia la cuenta. Mientras
///   tanto el consumidor no consulta el RUNT ni llama al API y deja el ítem para el fin de la pausa (<see cref="PausaHasta"/>).</item>
/// </list>
/// </summary>
/// <example>
/// <code>
/// if (freno.EnPausa) { item.ProximoIntentoEn = freno.PausaHasta; return; }
/// await freno.EsperarTurnoAsync(ct);
/// </code>
/// </example>
public sealed class FrenoGlobal : IDisposable
{
    private readonly Lock _candado = new();
    private readonly IOptions<OpcionesEjecucion> _opciones;
    private readonly TimeProvider _reloj;
    private readonly TokenBucketRateLimiter _tasa;
    private int _transitorios;
    private DateTimeOffset? _pausaHasta;

    public FrenoGlobal(IOptions<OpcionesEjecucion> opciones, TimeProvider reloj)
        : this(opciones, reloj, autoReponer: true)
    {
    }

    /// <summary>Con <paramref name="autoReponer"/> = false las fichas solo se reponen con <see cref="Reponer"/> (pruebas).</summary>
    internal FrenoGlobal(IOptions<OpcionesEjecucion> opciones, TimeProvider reloj, bool autoReponer)
    {
        ArgumentNullException.ThrowIfNull(opciones);
        ArgumentNullException.ThrowIfNull(reloj);
        _opciones = opciones;
        _reloj = reloj;
        var tasa = Math.Max(0.001, opciones.Value.TasaPorSegundo);
        PeriodoReposicion = TimeSpan.FromTicks(Math.Max(PeriodoMinimo.Ticks, (long)(TimeSpan.TicksPerSecond / tasa)));
        FichasPorPeriodo = Math.Max(1, (int)Math.Round(tasa * PeriodoReposicion.TotalSeconds));
        _tasa = new TokenBucketRateLimiter(new TokenBucketRateLimiterOptions
        {
            TokenLimit = Math.Max(1, opciones.Value.Rafaga),
            TokensPerPeriod = FichasPorPeriodo,
            ReplenishmentPeriod = PeriodoReposicion,
            AutoReplenishment = autoReponer,
            QueueLimit = 10_000,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
        });
    }

    /// <summary>Periodo de reposición más corto (granularidad del temporizador del limitador).</summary>
    public static readonly TimeSpan PeriodoMinimo = TimeSpan.FromMilliseconds(10);

    /// <summary>Cada cuánto entran fichas (1 s / TasaPorSegundo, con un mínimo de <see cref="PeriodoMinimo"/>).</summary>
    public TimeSpan PeriodoReposicion { get; }

    /// <summary>Fichas que entran en cada periodo (1 salvo con tasas de más de 100 por segundo).</summary>
    public int FichasPorPeriodo { get; }

    public bool EnPausa => PausaHasta is not null;

    /// <summary>Fin de la pausa en curso; null si no hay.</summary>
    public DateTimeOffset? PausaHasta
    {
        get
        {
            lock (_candado)
                return _pausaHasta is { } hasta && hasta > _reloj.GetUtcNow() ? hasta : null;
        }
    }

    public void RegistrarTransitorio()
    {
        lock (_candado)
        {
            _transitorios++;
            if (_transitorios >= Math.Max(1, _opciones.Value.TransitoriosParaPausa))
            {
                _pausaHasta = _reloj.GetUtcNow() + _opciones.Value.Pausa;
                _transitorios = 0;
            }
        }
    }

    public void RegistrarExito()
    {
        lock (_candado)
            _transitorios = 0;
    }

    /// <summary>Espera una ficha del balde. Las primeras <see cref="OpcionesEjecucion.Rafaga"/> salen juntas.</summary>
    public async Task EsperarTurnoAsync(CancellationToken ct)
    {
        using var ficha = await _tasa.AcquireAsync(1, ct).ConfigureAwait(false);
        if (!ficha.IsAcquired)
            throw new InvalidOperationException("El freno de impuestos rechazó la ficha (cola del limitador llena).");
    }

    /// <summary>Repone una tanda de fichas a mano (solo sin reposición automática).</summary>
    internal bool Reponer() => _tasa.TryReplenish();

    public void Dispose() => _tasa.Dispose();
}
