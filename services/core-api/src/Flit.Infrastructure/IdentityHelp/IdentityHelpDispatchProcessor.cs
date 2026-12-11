using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Flit.Infrastructure.IdentityHelp;

/// <summary>
/// Épica #14777 — el worker de la solicitud de ayuda de la captura manual: un <see cref="BackgroundService"/> dentro de core-api que
/// cada <c>PollSeconds</c> reclama las solicitudes con algún canal pendiente y las despacha (<see cref="IdentityHelpDispatcher"/>). El
/// arrendamiento por solicitud (<c>lease_until</c>) evita que dos réplicas despachen lo mismo. Un fallo del ciclo no tumba el proceso: se
/// registra y se reintenta en el siguiente.
/// </summary>
internal sealed partial class IdentityHelpDispatchProcessor(
    IServiceScopeFactory scopeFactory,
    IOptions<IdentityHelpOptions> options,
    ILogger<IdentityHelpDispatchProcessor> logger) : BackgroundService
{
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(25);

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

            try { await Task.Delay(TimeSpan.FromSeconds(Math.Max(5, options.Value.PollSeconds)), stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    internal async Task<IdentityHelpDispatchSummary> TickAsync(CancellationToken ct)
    {
        if (!options.Value.Enabled)
            return default;

        await using var scope = scopeFactory.CreateAsyncScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IdentityHelpDispatcher>();
        return await dispatcher.RunAsync(ct).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Ayuda de identidad: el ciclo de despacho falló; se reintenta en el siguiente.")]
    private static partial void LogTickFailed(ILogger logger, Exception ex);
}
