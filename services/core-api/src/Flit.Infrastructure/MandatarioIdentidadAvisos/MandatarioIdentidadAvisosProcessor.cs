using Flit.Queries.Domain.Time;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Flit.Infrastructure.MandatarioIdentidadAvisos;

/// <summary>
/// El «cron» de los avisos de identidad del mandatario (HU #14790): un <see cref="BackgroundService"/> dentro de core-api, al
/// estilo de <c>RuntConfirmationSchedulerProcessor</c>. Cada minuto mira la hora de Colombia y, cuando ya pasó
/// <c>HoraEnvio</c> y este proceso aún no corrió HOY, ejecuta el runner una vez. «Ya pasó» y no «es exactamente»: si el proceso
/// arranca después de la hora, el día corre igual al arrancar. Que esa marca viva solo en memoria es seguro: el
/// <c>UNIQUE (mandate_signer_id, fecha_aviso)</c> del runner evita duplicados tras un reinicio o con varias réplicas. Si la
/// corrida falla, se reintenta en el siguiente minuto (los ya avisados no se repiten).
/// </summary>
internal sealed partial class MandatarioIdentidadAvisosProcessor(
    IServiceScopeFactory scopeFactory,
    IOptions<MandatarioIdentidadAvisosOptions> options,
    TimeProvider clock,
    ILogger<MandatarioIdentidadAvisosProcessor> logger) : BackgroundService
{
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(40);
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(60);

    private DateOnly? _lastRunDay;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(StartupDelay, stoppingToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await TickAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogTickFailed(logger, ex);
            }

            try { await Task.Delay(PollInterval, stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    internal async Task TickAsync(CancellationToken ct)
    {
        var settings = options.Value;
        if (!settings.Enabled)
            return;

        var ahora = clock.GetUtcNow();
        if (!IsDue(settings.HoraEnvioLocal, _lastRunDay, ahora))
            return;

        await using var scope = scopeFactory.CreateAsyncScope();
        var runner = scope.ServiceProvider.GetRequiredService<MandatarioIdentidadAvisosRunner>();
        await runner.RunAsync(ct).ConfigureAwait(false);
        _lastRunDay = ColombiaTime.DayOf(ahora);
    }

    /// <summary>Decisión PURA: hoy (Colombia) ya pasó la hora configurada y este proceso no corrió hoy.</summary>
    internal static bool IsDue(TimeOnly horaEnvio, DateOnly? lastRunDay, DateTimeOffset nowUtc)
    {
        var local = ColombiaTime.From(nowUtc);
        if (TimeOnly.FromDateTime(local.DateTime) < horaEnvio)
            return false;
        return lastRunDay is null || lastRunDay.Value < DateOnly.FromDateTime(local.DateTime);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Avisos de identidad del mandatario: el ciclo falló; se reintenta en el siguiente minuto.")]
    private static partial void LogTickFailed(ILogger logger, Exception ex);
}
