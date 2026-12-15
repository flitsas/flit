using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Flit.Infrastructure.ProcedureMessages;

/// <summary>
/// Worker en segundo plano que drena <c>tramites.procedure_message_email_dispatches</c>
/// (Épica #14775, HU 2.2, ADR-0091). Un error de ciclo se registra sin detener el host.
/// </summary>
internal sealed partial class ProcedureMessageEmailDispatchProcessor(
    IServiceScopeFactory scopeFactory,
    IOptions<ProcedureMessageEmailOptions> options,
    ILogger<ProcedureMessageEmailDispatchProcessor> logger) : BackgroundService
{
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(20);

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

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(5, options.Value.PollSeconds)), stoppingToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    internal async Task<ProcedureMessageDispatchSummary> TickAsync(CancellationToken ct)
    {
        if (!options.Value.Enabled)
            return default;

        await using var scope = scopeFactory.CreateAsyncScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<ProcedureMessageEmailDispatcher>();
        return await dispatcher.RunAsync(ct).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Muro mensajes: el ciclo de despacho de correos falló; se reintentará en el siguiente.")]
    private static partial void LogTickFailed(ILogger logger, Exception ex);
}
