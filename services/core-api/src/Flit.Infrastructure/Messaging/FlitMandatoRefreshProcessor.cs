using System.Threading.Channels;
using Flit.Admin.Domain.Companies.MandateSigners;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Tramites.Estados;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Flit.Infrastructure.Messaging;

internal readonly record struct FlitMandatoRefreshRequest(Guid CompanyTenantId, Guid? ActorId);

/// <summary>
/// HU #15263 — cola en memoria (ADR-0024, sin brokers) de compañías cuyos mandatos hay que volver a emitir. Un
/// reinicio pierde lo encolado: el respaldo es «Regenerar mandato» en cada trámite.
/// </summary>
internal sealed class FlitMandatoRefreshQueue : IFlitMandatoRefresh
{
    private readonly Channel<FlitMandatoRefreshRequest> _channel =
        Channel.CreateUnbounded<FlitMandatoRefreshRequest>(new UnboundedChannelOptions { SingleReader = true });

    public ChannelReader<FlitMandatoRefreshRequest> Reader => _channel.Reader;

    public void Request(IReadOnlyCollection<Guid> companyTenantIds, Guid? actorId)
    {
        ArgumentNullException.ThrowIfNull(companyTenantIds);
        foreach (var companyTenantId in companyTenantIds)
        {
            _channel.Writer.TryWrite(new FlitMandatoRefreshRequest(companyTenantId, actorId));
        }
    }
}

/// <summary>
/// HU #15263 — vuelve a emitir, uno a uno, los mandatos de los trámites que aún no se entregan al organismo. El
/// firmante lo decide la prelación de ese momento; los entregados, rechazados y finales no se tocan.
/// </summary>
internal sealed partial class FlitMandatoRefreshProcessor(
    FlitMandatoRefreshQueue queue,
    IServiceScopeFactory scopeFactory,
    ILogger<FlitMandatoRefreshProcessor> logger) : BackgroundService
{
    private const string TipoMandato = "mandato";

    internal static readonly string[] EstadosSinEntregar =
        [TramiteEstado.Borrador, TramiteEstado.Preparado, TramiteEstado.Preasignacion, TramiteEstado.Asignado];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var request in queue.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await ProcessAsync(request, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
#pragma warning disable CA1031 // Una compañía fallida no tumba la cola.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogCompanyFailed(logger, ex, request.CompanyTenantId);
            }
        }
    }

    internal async Task ProcessAsync(FlitMandatoRefreshRequest request, CancellationToken cancellationToken)
    {
        var ids = await ListPendingAsync(request.CompanyTenantId, cancellationToken).ConfigureAwait(false);
        var done = 0;
        foreach (var id in ids)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                // Scope por trámite: sin change tracker compartido entre documentos.
                await using var scope = scopeFactory.CreateAsyncScope();
                var (_, error) = await scope.ServiceProvider.GetRequiredService<IMandatoRegenerador>()
                    .RegenerarMandatoAsync(id, request.CompanyTenantId, request.ActorId, cancellationToken)
                    .ConfigureAwait(false);
                if (error is null)
                {
                    done++;
                }
                else
                {
                    LogNotRefreshed(logger, id, error);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
#pragma warning disable CA1031 // Un trámite fallido no detiene a los demás.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogFailed(logger, ex, id);
            }
        }

        LogFinished(logger, request.CompanyTenantId, done, ids.Count);
    }

    private async Task<List<Guid>> ListPendingAsync(Guid companyTenantId, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<FlitDbContext>();
        return await CrossTenantRead.ExecuteAsync(
            context,
            () => context.ProcedureInstances.AsNoTracking()
                .Where(p => p.TenantId == companyTenantId
                    && p.DeletedAt == null
                    && !p.IsMigrated
                    && EstadosSinEntregar.Contains(p.Status)
                    && p.Attachments.Any(a => a.Tipo == TipoMandato))
                .OrderByDescending(p => p.CreatedAt)
                .Select(p => p.Id)
                .ToListAsync(cancellationToken),
            cancellationToken).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Mandatos de la compañía {CompanyTenantId} actualizados: {Done} de {Total} trámites sin entregar.")]
    private static partial void LogFinished(ILogger logger, Guid companyTenantId, int done, int total);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "El mandato del trámite {InstanceId} no se actualizó ({Error}).")]
    private static partial void LogNotRefreshed(ILogger logger, Guid instanceId, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Falló la actualización del mandato del trámite {InstanceId}.")]
    private static partial void LogFailed(ILogger logger, Exception ex, Guid instanceId);

    [LoggerMessage(Level = LogLevel.Error,
        Message = "Falló la actualización de mandatos de la compañía {CompanyTenantId}.")]
    private static partial void LogCompanyFailed(ILogger logger, Exception ex, Guid companyTenantId);
}
