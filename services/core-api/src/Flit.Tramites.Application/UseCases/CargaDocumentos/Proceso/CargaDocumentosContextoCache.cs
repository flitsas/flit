using System.Collections.Concurrent;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;

/// <summary>
/// Épica #14676 (HU #15001) — memoria del worker (singleton) con la foto de cada lote: una carga de faltantes por lote y no una
/// por archivo (NFR «sin N+1»). La foto vence a los <see cref="Vigencia"/> para que un cambio de estado o un adjunto nuevo hecho
/// mientras corre un lote largo se note («estado cambió durante el proceso»); la confirmación (HU 3.4) vuelve a validar de
/// todos modos. Una carga que falla no se guarda: el siguiente archivo reintenta.
/// </summary>
public sealed class CargaDocumentosContextoCache(TimeProvider? reloj = null, TimeSpan? vigencia = null)
{
    public static readonly TimeSpan VigenciaPredeterminada = TimeSpan.FromMinutes(2);

    private readonly ConcurrentDictionary<Guid, (DateTimeOffset Desde, Lazy<Task<CargaDocumentosContextoLote>> Carga)> _porLote = new();

    public TimeSpan Vigencia { get; } = vigencia ?? VigenciaPredeterminada;

    private DateTimeOffset Ahora => (reloj ?? TimeProvider.System).GetUtcNow();

    /// <summary>La foto vigente del lote o, si no hay (o venció), la que arma <paramref name="cargar"/> (una sola ejecución concurrente).</summary>
    public async Task<CargaDocumentosContextoLote> ObtenerAsync(Guid loteId, Func<Task<CargaDocumentosContextoLote>> cargar)
    {
        ArgumentNullException.ThrowIfNull(cargar);
        var ahora = Ahora;
        var entrada = _porLote.AddOrUpdate(
            loteId,
            _ => (ahora, new Lazy<Task<CargaDocumentosContextoLote>>(cargar)),
            (_, actual) => ahora - actual.Desde >= Vigencia ? (ahora, new Lazy<Task<CargaDocumentosContextoLote>>(cargar)) : actual);
        try
        {
            return await entrada.Carga.Value.ConfigureAwait(false);
        }
        catch
        {
            // Una carga fallida no se queda en memoria: el próximo archivo la intenta de nuevo.
            _porLote.TryRemove(new KeyValuePair<Guid, (DateTimeOffset, Lazy<Task<CargaDocumentosContextoLote>>)>(loteId, entrada));
            throw;
        }
    }

    /// <summary>Olvida la foto de un lote (cuando termina su análisis).</summary>
    public void Olvidar(Guid loteId) => _porLote.TryRemove(loteId, out _);
}
