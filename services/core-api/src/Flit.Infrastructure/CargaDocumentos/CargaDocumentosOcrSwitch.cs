using Flit.Admin.Application.Plataforma.CargaDocumentosOcr;
using Flit.Tramites.Application.Storage;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Flit.Infrastructure.CargaDocumentos;

/// <summary>
/// Lee el interruptor de OCR y el límite de zip de la carga masiva con una caché de 15 s (Épica #14676, HU #15009). Es singleton y abre su
/// propio scope por lectura, así sirve igual a un endpoint y a un worker. Si la lectura falla devuelve el último valor conocido y, sin
/// ninguno, el valor por defecto (OCR encendido, 200 MB): nunca rompe la carga.
/// </summary>
internal sealed partial class CargaDocumentosOcrSwitch(IServiceScopeFactory scopes, IMemoryCache cache, ILogger<CargaDocumentosOcrSwitch> logger) : ICargaDocumentosOcrSwitch
{
    public static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(15);
    private const string CacheKey = "carga-documentos-ocr-config";
    private const string LastKnownKey = "carga-documentos-ocr-config-last";

    public async Task<CargaDocumentosOcrConfig> GetAsync(CancellationToken cancellationToken = default)
    {
        if (cache.TryGetValue(CacheKey, out CargaDocumentosOcrConfig? cached) && cached is not null)
            return cached;

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var store = scope.ServiceProvider.GetRequiredService<ICargaDocumentosOcrSettingsStore>();
            var settings = await store.GetAsync(cancellationToken).ConfigureAwait(false);
            var config = new CargaDocumentosOcrConfig(settings.Enabled, settings.MaxZipMb);
            cache.Set(CacheKey, config, CacheTtl);
            cache.Set(LastKnownKey, config);
            return config;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LecturaFallida(ex);
            return cache.TryGetValue(LastKnownKey, out CargaDocumentosOcrConfig? last) && last is not null ? last : CargaDocumentosOcrConfig.Default;
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "No se pudo leer la configuración del OCR de la carga masiva; se usa el último valor conocido o el de por defecto.")]
    private partial void LecturaFallida(Exception ex);
}
