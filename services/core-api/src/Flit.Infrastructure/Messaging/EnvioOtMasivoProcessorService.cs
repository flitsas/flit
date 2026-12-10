using Flit.Tramites.Application.EnvioOtMasivo;
using Flit.Tramites.Domain.Repositories;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Flit.Infrastructure.Messaging;

/// <summary>
/// Worker del cambio masivo asignado → entregado (HU #14910). Mismo patrón que
/// <see cref="BulkTramitesBatchProcessorService"/>: cola en BD, UN lote a la vez, ítems en secuencia y reclamo de
/// lotes huérfanos. Entre ítems espera <c>EnvioOtMasivo:PausaEntreItemsMs</c> (default 500 ms) para no saturar al RUNT
/// (la validación de SOAT consulta al proveedor; ver HU #12309).
/// </summary>
internal sealed class EnvioOtMasivoProcessorService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<EnvioOtMasivoProcessorService> logger) : BackgroundService
{
    internal const string PausaConfigKey = "EnvioOtMasivo:PausaEntreItemsMs";
    internal const int PausaPorDefectoMs = 500;

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(7);
    private const int MaxBatchesPerCycle = 5;

    /// <summary>Un lote «en proceso» sin ningún ítem resuelto en este tiempo se considera huérfano y se reclama.</summary>
    private static readonly TimeSpan ReclaimAfter = TimeSpan.FromMinutes(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(StartupDelay, stoppingToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessQueuedAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
#pragma warning disable CA1031 // Un ciclo fallido no puede matar al worker: se reintenta al siguiente.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                EnvioOtMasivoWorkerLog.CycleError(logger, ex);
            }

            try { await Task.Delay(PollInterval, stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task ProcessQueuedAsync(CancellationToken ct)
    {
        var pausa = TimeSpan.FromMilliseconds(Math.Max(0, configuration.GetValue(PausaConfigKey, PausaPorDefectoMs)));

        IReadOnlyList<Guid> pendientes;
        using (var scope = scopeFactory.CreateScope())
        {
            var repository = scope.ServiceProvider.GetRequiredService<IEnvioOtMasivoRepository>();
            pendientes = await repository
                .ListQueuedIdsAsync(MaxBatchesPerCycle, DateTimeOffset.UtcNow - ReclaimAfter, ct).ConfigureAwait(false);
        }

        foreach (var loteId in pendientes)
        {
            using var batchScope = scopeFactory.CreateScope();
            var processor = batchScope.ServiceProvider.GetRequiredService<EnvioOtMasivoBatchProcessor>();
            await processor.ProcessAsync(loteId, pausa, ct).ConfigureAwait(false);
        }
    }
}

internal static partial class EnvioOtMasivoWorkerLog
{
    [LoggerMessage(Level = LogLevel.Error,
        Message = "Cambio masivo a entregado: falló el ciclo de procesamiento de lotes; se reintentará.")]
    public static partial void CycleError(ILogger logger, Exception ex);
}
