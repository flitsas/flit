using Flit.Tramites.Domain.Entities.EnvioOtMasivo;
using Flit.Tramites.Domain.Repositories;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>HU #14910 — persistencia del cambio masivo asignado → entregado. Toda lectura de API filtra por tenant.</summary>
internal sealed class EnvioOtMasivoRepository(FlitDbContext db) : IEnvioOtMasivoRepository
{
    private const string UniqueViolation = "23505";

    public async Task<bool> TryAddAsync(EnvioOtMasivoLote lote, CancellationToken ct = default)
    {
        db.EnvioOtMasivoLotes.Add(lote);
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: UniqueViolation, ConstraintName: "uq_envio_ot_masivo_lotes_clave" })
        {
            db.ChangeTracker.Clear();
            return false;
        }
    }

    public Task<EnvioOtMasivoLote?> GetByClaveAsync(string clave, CancellationToken ct = default) =>
        db.EnvioOtMasivoLotes.AsNoTracking().FirstOrDefaultAsync(l => l.Clave == clave, ct);

    public Task<EnvioOtMasivoLote?> GetAsync(Guid? tenantId, Guid loteId, CancellationToken ct = default) =>
        db.EnvioOtMasivoLotes.AsNoTracking()
            .FirstOrDefaultAsync(l => l.Id == loteId && (tenantId == null || l.TenantId == tenantId), ct);

    public Task<EnvioOtMasivoLote?> GetForProcessingAsync(Guid loteId, CancellationToken ct = default) =>
        db.EnvioOtMasivoLotes.AsNoTracking().FirstOrDefaultAsync(l => l.Id == loteId, ct);

    public async Task<IReadOnlyDictionary<string, int>> CountByResultadoAsync(Guid loteId, CancellationToken ct = default) =>
        await db.EnvioOtMasivoItems.AsNoTracking()
            .Where(i => i.LoteId == loteId)
            .GroupBy(i => i.Resultado)
            .Select(g => new { g.Key, N = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.N, ct).ConfigureAwait(false);

    public async Task<(IReadOnlyList<EnvioOtMasivoItem> Items, int TotalCount)> ListItemsAsync(
        Guid loteId, string? resultado, int page, int pageSize, CancellationToken ct = default)
    {
        var query = db.EnvioOtMasivoItems.AsNoTracking().Where(i => i.LoteId == loteId);
        if (resultado is not null)
            query = query.Where(i => i.Resultado == resultado);
        var total = await query.CountAsync(ct).ConfigureAwait(false);
        var items = await query.OrderBy(i => i.Linea).Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(ct).ConfigureAwait(false);
        return (items, total);
    }

    public async Task<IReadOnlyList<Guid>> ListPendingItemIdsAsync(Guid loteId, CancellationToken ct = default) =>
        await db.EnvioOtMasivoItems.AsNoTracking()
            .Where(i => i.LoteId == loteId && i.Resultado == EnvioOtMasivoResultado.Pendiente)
            .OrderBy(i => i.Linea).Select(i => i.Id).ToListAsync(ct).ConfigureAwait(false);

    public Task<EnvioOtMasivoItem?> GetItemAsync(Guid itemId, CancellationToken ct = default) =>
        db.EnvioOtMasivoItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId, ct);

    public async Task<bool> SetItemResultAsync(
        Guid itemId, string resultado, string? codigo, string? detalle, DateTimeOffset now, CancellationToken ct = default)
    {
        var n = await db.EnvioOtMasivoItems
            .Where(i => i.Id == itemId && i.Resultado == EnvioOtMasivoResultado.Pendiente)
            .ExecuteUpdateAsync(s => s
                .SetProperty(i => i.Resultado, resultado)
                .SetProperty(i => i.Codigo, codigo)
                .SetProperty(i => i.Detalle, detalle)
                .SetProperty(i => i.ProcesadoEn, now), ct).ConfigureAwait(false);
        if (n == 0)
            return false;

        await db.EnvioOtMasivoLotes
            .Where(l => db.EnvioOtMasivoItems.Any(i => i.Id == itemId && i.LoteId == l.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.LastProgressAt, now), ct).ConfigureAwait(false);
        return true;
    }

    public Task MarkStartedAsync(Guid loteId, DateTimeOffset now, CancellationToken ct = default) =>
        db.EnvioOtMasivoLotes.Where(l => l.Id == loteId && l.Estado != EnvioOtMasivoEstado.Terminado)
            .ExecuteUpdateAsync(s => s
                .SetProperty(l => l.Estado, EnvioOtMasivoEstado.EnProceso)
                .SetProperty(l => l.StartedAt, l => l.StartedAt ?? now)
                .SetProperty(l => l.LastProgressAt, now), ct);

    public Task MarkFinishedAsync(Guid loteId, DateTimeOffset now, CancellationToken ct = default) =>
        db.EnvioOtMasivoLotes.Where(l => l.Id == loteId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(l => l.Estado, EnvioOtMasivoEstado.Terminado)
                .SetProperty(l => l.FinishedAt, now)
                .SetProperty(l => l.LastProgressAt, now), ct);

    public Task ReopenAsync(Guid loteId, DateTimeOffset now, CancellationToken ct = default) =>
        db.EnvioOtMasivoLotes.Where(l => l.Id == loteId && l.Estado == EnvioOtMasivoEstado.Terminado)
            .ExecuteUpdateAsync(s => s
                .SetProperty(l => l.Estado, EnvioOtMasivoEstado.EnCola)
                .SetProperty(l => l.FinishedAt, (DateTimeOffset?)null)
                .SetProperty(l => l.LastProgressAt, now), ct);

    public Task<int> ResetFailedAsync(Guid loteId, CancellationToken ct = default) =>
        db.EnvioOtMasivoItems.Where(i => i.LoteId == loteId && i.Resultado == EnvioOtMasivoResultado.Fallido)
            .ExecuteUpdateAsync(s => s
                .SetProperty(i => i.Resultado, EnvioOtMasivoResultado.Pendiente)
                .SetProperty(i => i.Codigo, (string?)null)
                .SetProperty(i => i.Detalle, (string?)null)
                .SetProperty(i => i.ProcesadoEn, (DateTimeOffset?)null), ct);

    public async Task<IReadOnlyList<Guid>> ListQueuedIdsAsync(int top, DateTimeOffset reclaimBefore, CancellationToken ct = default) =>
        await db.EnvioOtMasivoLotes.AsNoTracking()
            .Where(l => l.Estado == EnvioOtMasivoEstado.EnCola
                || (l.Estado == EnvioOtMasivoEstado.EnProceso
                    && (l.LastProgressAt ?? l.StartedAt ?? l.CreatedAt) < reclaimBefore))
            .OrderBy(l => l.CreatedAt).Take(top).Select(l => l.Id)
            .ToListAsync(ct).ConfigureAwait(false);

    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}
