using Flit.Tramites.Domain.Entities.EnvioOtMasivo;

namespace Flit.Tramites.Domain.Repositories;

/// <summary>Persistencia de los lotes de «Enviar al OT» masivo (HU #14910).</summary>
public interface IEnvioOtMasivoRepository
{
    /// <summary>Agrega el lote con sus ítems y guarda. Devuelve false si la clave (global) ya existe (carrera de idempotencia).</summary>
    Task<bool> TryAddAsync(EnvioOtMasivoLote lote, CancellationToken ct = default);

    /// <summary>Lote por clave GLOBAL, sin filtro de alcance: el llamador decide si está dentro de su alcance.</summary>
    Task<EnvioOtMasivoLote?> GetByClaveAsync(string clave, CancellationToken ct = default);

    /// <summary>Lote sin ítems dentro del alcance: <paramref name="tenantId"/> null = Super Admin (cualquiera); si no, solo el de esa compañía (otro ⇒ null ⇒ 404).</summary>
    Task<EnvioOtMasivoLote?> GetAsync(Guid? tenantId, Guid loteId, CancellationToken ct = default);

    /// <summary>Lote por id SIN filtro de tenant: solo para el worker.</summary>
    Task<EnvioOtMasivoLote?> GetForProcessingAsync(Guid loteId, CancellationToken ct = default);

    /// <summary>Conteo de ítems por resultado.</summary>
    Task<IReadOnlyDictionary<string, int>> CountByResultadoAsync(Guid loteId, CancellationToken ct = default);

    Task<(IReadOnlyList<EnvioOtMasivoItem> Items, int TotalCount)> ListItemsAsync(
        Guid loteId, string? resultado, int page, int pageSize, CancellationToken ct = default);

    /// <summary>Ids de ítems <c>pendiente</c> del lote, en orden de línea.</summary>
    Task<IReadOnlyList<Guid>> ListPendingItemIdsAsync(Guid loteId, CancellationToken ct = default);

    /// <summary>Ítem sin seguimiento de cambios (el resultado se registra con <see cref="SetItemResultAsync"/>).</summary>
    Task<EnvioOtMasivoItem?> GetItemAsync(Guid itemId, CancellationToken ct = default);

    /// <summary>Registra el resultado de un ítem aún <c>pendiente</c> (independiente del ChangeTracker). Devuelve false si ya no estaba pendiente.</summary>
    Task<bool> SetItemResultAsync(
        Guid itemId, string resultado, string? codigo, string? detalle, DateTimeOffset now, CancellationToken ct = default);

    /// <summary><c>en_cola → en_proceso</c> (o refresca el avance de un lote reclamado).</summary>
    Task MarkStartedAsync(Guid loteId, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Marca <c>terminado</c> con fecha de cierre.</summary>
    Task MarkFinishedAsync(Guid loteId, DateTimeOffset now, CancellationToken ct = default);

    /// <summary><c>terminado → en_cola</c> (reintento). Un lote ya en curso queda como está.</summary>
    Task ReopenAsync(Guid loteId, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Pasa a <c>pendiente</c> SOLO los ítems <c>fallido</c> del lote. Devuelve cuántos.</summary>
    Task<int> ResetFailedAsync(Guid loteId, CancellationToken ct = default);

    /// <summary>Lotes por procesar: <c>en_cola</c> y <c>en_proceso</c> sin avance desde <paramref name="reclaimBefore"/>.</summary>
    Task<IReadOnlyList<Guid>> ListQueuedIdsAsync(int top, DateTimeOffset reclaimBefore, CancellationToken ct = default);

    Task SaveChangesAsync(CancellationToken ct = default);
}
