using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities.EnvioOtMasivo;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Flit.Tramites.Application.EnvioOtMasivo;

/// <summary>Costura de prueba sobre «Enviar al OT» (el handler es sealed): un envío por trámite y tenant.</summary>
public interface IEnvioOtMasivoEnviador
{
    Task<(string? Error, string? Warning)> EnviarAsync(Guid id, Guid tenantId, Guid? changedBy, CancellationToken ct);
}

/// <summary>
/// Usa <see cref="EnviarAlOtHandler"/> TAL CUAL (decisión de producto): con su notificación normal de firmas, que solo
/// envía si un trámite pierde una firma entre la vista previa y la aplicación. Checks SOAT/impuesto en <c>null</c>: las
/// marcas puestas por FLITO están protegidas y no se tocan.
/// </summary>
public sealed class EnvioOtMasivoEnviador(EnviarAlOtHandler handler) : IEnvioOtMasivoEnviador
{
    public async Task<(string? Error, string? Warning)> EnviarAsync(Guid id, Guid tenantId, Guid? changedBy, CancellationToken ct)
    {
        var (_, error, warning) = await handler.HandleAsync(id, tenantId, changedBy, new EnviarAlOtRequest(), ct).ConfigureAwait(false);
        return (error, warning);
    }
}

/// <summary>
/// Aplica UN ítem con la MISMA lógica de «Enviar al OT» (<see cref="EnviarAlOtHandler"/>), con el tenant del ítem y sin tocar las marcas SOAT/impuesto (request vacío: las de FLITO están protegidas). Pensado para
/// correr en su propio scope DI (una transacción por ítem; un fallo no corta el lote).
/// </summary>
public sealed class EnvioOtMasivoItemProcessor(
    IEnvioOtMasivoRepository repo,
    IProcedureInstanceRepository instances,
    IEnvioOtMasivoEnviador enviador,
    TimeProvider clock,
    ILogger<EnvioOtMasivoItemProcessor> logger)
{
    public const string ErrorInesperado = "error_inesperado";

    public async Task ProcessAsync(Guid itemId, CancellationToken ct = default)
    {
        var item = await repo.GetItemAsync(itemId, ct).ConfigureAwait(false);
        if (item is null || item.Resultado != EnvioOtMasivoResultado.Pendiente)
            return;

        var (resultado, codigo, detalle) = await AplicarAsync(item, ct).ConfigureAwait(false);
        await repo.SetItemResultAsync(itemId, resultado, codigo, detalle, clock.GetUtcNow(), ct).ConfigureAwait(false);
    }

    private async Task<(string Resultado, string? Codigo, string? Detalle)> AplicarAsync(
        EnvioOtMasivoItem item, CancellationToken ct)
    {
        try
        {
            var lote = await repo.GetForProcessingAsync(item.LoteId, ct).ConfigureAwait(false);
            if (lote is null)
                return (EnvioOtMasivoResultado.Fallido, "lote_no_encontrado", "El lote ya no existe.");

            // Idempotencia (AC6): si el trámite ya está entregado NO se escribe historial ni se llama al handler.
            // El tenant es el del ÍTEM (un lote de Super Admin abarca varias compañías).
            if (item.TenantId is not { } tenantId)
                return (EnvioOtMasivoResultado.Fallido, "not_found", "No se encontró el trámite en esta compañía.");
            var instance = await instances.GetByIdAsync(item.ProcedureInstanceId, tenantId, ct).ConfigureAwait(false);
            if (instance is null)
                return (EnvioOtMasivoResultado.Fallido, "not_found", "No se encontró el trámite en esta compañía.");
            if (instance.Status == TramiteEstado.Entregado)
                return (EnvioOtMasivoResultado.Omitido, EnvioOtMasivoVeredicto.YaEntregado, "El trámite ya estaba entregado.");

            var (error, warning) = await enviador
                .EnviarAsync(item.ProcedureInstanceId, tenantId, lote.CreatedBy, ct).ConfigureAwait(false);

            if (error is null)
                return warning == EnviarAlOtHandler.SoatNoVigenteAdvertencia
                    ? (EnvioOtMasivoResultado.EntregadoAdvertencia, warning,
                        "Se envió al OT SIN SOAT vigente: la compañía permite continuar.")
                    : (EnvioOtMasivoResultado.Entregado, null, null);

            return (EnvioOtMasivoResultado.Fallido, error, Detalle(error));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
#pragma warning disable CA1031 // Un ítem malo no corta el lote: se registra como fallido y sigue el siguiente.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            EnvioOtMasivoLog.ItemFallo(logger, ex, item.Id, item.LoteId);
            return (EnvioOtMasivoResultado.Fallido, ErrorInesperado, "Error inesperado al procesar el trámite; se puede reintentar.");
        }
    }

    private static string Detalle(string codigo) => codigo switch
    {
        EnviarAlOtHandler.SoatNoVigente => "El RUNT no reporta un SOAT vigente y la compañía no permite continuar sin él.",
        TramiteEstadoErrores.FirmaPendiente => "Faltan firmas por completar.",
        TramiteEstadoErrores.IdentidadVencida => "La identidad de una parte está vencida: usa «Reenviar validación».",
        TramiteEstadoErrores.TransicionNoPermitida => "El trámite ya no está en «asignado».",
        TramiteEstadoErrores.ConflictoConcurrencia => "El trámite cambió mientras se procesaba.",
        "not_found" => "No se encontró el trámite en esta compañía.",
        _ => "No se pudo enviar el trámite al organismo de tránsito.",
    };
}

/// <summary>
/// Vacía un lote: ítems <c>pendiente</c> EN SECUENCIA (la velocidad hacia el RUNT la limita la pausa entre ítems; ver
/// HU #12309), cada uno en su scope DI. Repite hasta que no queden pendientes (un reintento puede añadir más mientras corre).
/// </summary>
public sealed class EnvioOtMasivoBatchProcessor(
    IServiceScopeFactory scopeFactory,
    IEnvioOtMasivoRepository repo,
    TimeProvider clock)
{
    public async Task ProcessAsync(Guid loteId, TimeSpan pausaEntreItems, CancellationToken ct = default)
    {
        var lote = await repo.GetForProcessingAsync(loteId, ct).ConfigureAwait(false);
        if (lote is null || lote.Estado is not (EnvioOtMasivoEstado.EnCola or EnvioOtMasivoEstado.EnProceso))
            return;

        await repo.MarkStartedAsync(loteId, clock.GetUtcNow(), ct).ConfigureAwait(false);

        while (true)
        {
            var pendientes = await repo.ListPendingItemIdsAsync(loteId, ct).ConfigureAwait(false);
            if (pendientes.Count == 0)
                break;

            foreach (var itemId in pendientes)
            {
                using (var scope = scopeFactory.CreateScope())
                {
                    var item = scope.ServiceProvider.GetRequiredService<EnvioOtMasivoItemProcessor>();
                    await item.ProcessAsync(itemId, ct).ConfigureAwait(false);
                }

                if (pausaEntreItems > TimeSpan.Zero)
                    await Task.Delay(pausaEntreItems, clock, ct).ConfigureAwait(false);
            }
        }

        await repo.MarkFinishedAsync(loteId, clock.GetUtcNow(), ct).ConfigureAwait(false);
    }
}

internal static partial class EnvioOtMasivoLog
{
    [LoggerMessage(Level = LogLevel.Error,
        Message = "Cambio masivo a entregado: el ítem {ItemId} del lote {LoteId} falló con una excepción no controlada.")]
    public static partial void ItemFallo(ILogger logger, Exception ex, Guid itemId, Guid loteId);
}
