using Flit.Tramites.Application.Storage;
using Flit.Tramites.Domain.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos;

/// <summary>Resultado de un ciclo de <see cref="PurgarCargaDocumentosVencidosHandler"/>.</summary>
/// <param name="Vencidos">Lotes vencidos encontrados (como mucho <see cref="PurgarCargaDocumentosVencidosHandler.MaxPorCiclo"/>).</param>
/// <param name="Purgados">Purgados en este ciclo.</param>
/// <param name="Fallidos">Lotes cuya purga lanzó; se reintentan en el ciclo siguiente.</param>
public sealed record PurgaCargaResultado(int Vencidos, int Purgados, int Fallidos);

/// <summary>
/// Épica #14676 (HU #14999, ADR-0100 §11, patrón ADR-0070 D4 / Épica #13216) — purga de los temporales del lote de carga masiva de
/// documentos. Por cada lote vencido (<c>expires_at</c>, inactividad de <c>inactivity_expiry_days</c> sin confirmar, o retención de
/// <c>retention_hours</c> tras terminar) llama a <see cref="ICargaDocumentosLoteRepository.PurgarAsync"/>: borrado criptográfico
/// (la DEK se destruye; el almacenamiento no borra), lote «expirado» y <c>lote_purgado</c> en la auditoría, cada lote en su propia
/// transacción con lock: un fallo no frena a los demás. Después intenta el borrado best-effort de los objetos. Idempotente:
/// correr dos veces no falla ni toca lo ya purgado. Lo adjuntado al trámite no depende de esta purga (tiene su propia copia).
/// </summary>
/// <remarks>Uso de ejemplo: <c>var r = await handler.HandleAsync(ct); // r.Purgados</c>. Lo invoca <c>CargaDocumentosPurgaProcessor</c>.</remarks>
public sealed partial class PurgarCargaDocumentosVencidosHandler(
    ICargaDocumentosLoteRepository repositorio,
    ICargaDocumentosTemporales temporales,
    ILogger<PurgarCargaDocumentosVencidosHandler>? logger = null,
    TimeProvider? reloj = null,
    LicenciasOt.LicenciasOtContextoFresco? licencias = null)
{
    /// <summary>Lotes que se purgan como mucho por ciclo; el carril repite el ciclo mientras salga lleno.</summary>
    public const int MaxPorCiclo = 100;

    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;
    private readonly TimeProvider _reloj = reloj ?? TimeProvider.System;

    public async Task<PurgaCargaResultado> HandleAsync(CancellationToken ct = default)
    {
        var ahora = _reloj.GetUtcNow();
        var settings = await repositorio.ObtenerSettingsAsync(ct).ConfigureAwait(false);
        var politica = new PoliticaPurgaCarga(
            ahora, ahora - TimeSpan.FromDays(settings.InactivityExpiryDays), ahora - TimeSpan.FromHours(settings.RetentionHours));

        var vencidos = await repositorio.ObtenerPurgablesAsync(politica, MaxPorCiclo, ct).ConfigureAwait(false);
        int purgados = 0, fallidos = 0;
        foreach (var lote in vencidos)
        {
            try
            {
                // NoPurgado = otro ciclo, la cancelación o una actividad reciente se adelantaron: no es un error.
                var r = await repositorio.PurgarAsync(lote.LoteId, lote.TenantId, politica, ct).ConfigureAwait(false);
                licencias?.Olvidar(lote.LoteId); // HU #15066: lote vencido o purgado, la foto fresca no sobrevive
                if (!r.Purgado)
                    continue;
                purgados++;
                temporales.Descartar(r.RutasAlmacen);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                fallidos++;
                LogPurgaFallida(_logger, lote.LoteId, ex.GetType().Name);
            }
        }

        return new PurgaCargaResultado(vencidos.Count, purgados, fallidos);
    }

    [LoggerMessage(Level = LogLevel.Error,
        Message = "Lote de carga {LoteId}: la purga lanzó {Tipo}; se reintentará en el ciclo siguiente.")]
    private static partial void LogPurgaFallida(ILogger logger, Guid loteId, string tipo);
}
