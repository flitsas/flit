using Flit.Tramites.Domain.Entities.EnvioOtMasivo;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.Tests.EnvioOtMasivo;

/// <summary>Repositorio en memoria del cambio masivo (HU #14910) con las mismas reglas de alcance que el real.</summary>
internal sealed class FakeEnvioOtMasivoRepository : IEnvioOtMasivoRepository
{
    public List<EnvioOtMasivoLote> Lotes { get; } = [];
    public List<(string Op, Guid Id)> Llamadas { get; } = [];

    public IEnumerable<EnvioOtMasivoItem> Items => Lotes.SelectMany(l => l.Items);

    public Task<bool> TryAddAsync(EnvioOtMasivoLote lote, CancellationToken ct = default)
    {
        if (Lotes.Any(l => l.Clave == lote.Clave))
            return Task.FromResult(false);
        Lotes.Add(lote);
        return Task.FromResult(true);
    }

    public Task<EnvioOtMasivoLote?> GetByClaveAsync(string clave, CancellationToken ct = default) =>
        Task.FromResult(Lotes.FirstOrDefault(l => l.Clave == clave));

    public Task<EnvioOtMasivoLote?> GetAsync(Guid? tenantId, Guid loteId, CancellationToken ct = default) =>
        Task.FromResult(Lotes.FirstOrDefault(l => l.Id == loteId && (tenantId is null || l.TenantId == tenantId)));

    public Task<EnvioOtMasivoLote?> GetForProcessingAsync(Guid loteId, CancellationToken ct = default) =>
        Task.FromResult(Lotes.FirstOrDefault(l => l.Id == loteId));

    public Task<IReadOnlyDictionary<string, int>> CountByResultadoAsync(Guid loteId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyDictionary<string, int>>(
            Items.Where(i => i.LoteId == loteId).GroupBy(i => i.Resultado).ToDictionary(g => g.Key, g => g.Count()));

    public Task<(IReadOnlyList<EnvioOtMasivoItem> Items, int TotalCount)> ListItemsAsync(
        Guid loteId, string? resultado, int page, int pageSize, CancellationToken ct = default)
    {
        var q = Items.Where(i => i.LoteId == loteId && (resultado is null || i.Resultado == resultado)).OrderBy(i => i.Linea).ToList();
        return Task.FromResult<(IReadOnlyList<EnvioOtMasivoItem>, int)>((q.Skip((page - 1) * pageSize).Take(pageSize).ToList(), q.Count));
    }

    public Task<IReadOnlyList<Guid>> ListPendingItemIdsAsync(Guid loteId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Guid>>(Items.Where(i => i.LoteId == loteId && i.Resultado == EnvioOtMasivoResultado.Pendiente)
            .OrderBy(i => i.Linea).Select(i => i.Id).ToList());

    public Task<EnvioOtMasivoItem?> GetItemAsync(Guid itemId, CancellationToken ct = default) =>
        Task.FromResult(Items.FirstOrDefault(i => i.Id == itemId));

    public Task<bool> SetItemResultAsync(Guid itemId, string resultado, string? codigo, string? detalle, DateTimeOffset now, CancellationToken ct = default)
    {
        var item = Items.FirstOrDefault(i => i.Id == itemId && i.Resultado == EnvioOtMasivoResultado.Pendiente);
        if (item is null)
            return Task.FromResult(false);
        item.Resultado = resultado;
        item.Codigo = codigo;
        item.Detalle = detalle;
        item.ProcesadoEn = now;
        return Task.FromResult(true);
    }

    public Task MarkStartedAsync(Guid loteId, DateTimeOffset now, CancellationToken ct = default)
    {
        Llamadas.Add(("started", loteId));
        Lotes.First(l => l.Id == loteId).Estado = EnvioOtMasivoEstado.EnProceso;
        return Task.CompletedTask;
    }

    public Task MarkFinishedAsync(Guid loteId, DateTimeOffset now, CancellationToken ct = default)
    {
        Llamadas.Add(("finished", loteId));
        var l = Lotes.First(x => x.Id == loteId);
        l.Estado = EnvioOtMasivoEstado.Terminado;
        l.FinishedAt = now;
        return Task.CompletedTask;
    }

    public Task ReopenAsync(Guid loteId, DateTimeOffset now, CancellationToken ct = default)
    {
        Llamadas.Add(("reopen", loteId));
        var l = Lotes.First(x => x.Id == loteId);
        if (l.Estado == EnvioOtMasivoEstado.Terminado)
        {
            l.Estado = EnvioOtMasivoEstado.EnCola;
            l.FinishedAt = null;
        }

        return Task.CompletedTask;
    }

    public Task<int> ResetFailedAsync(Guid loteId, CancellationToken ct = default)
    {
        var fallidos = Items.Where(i => i.LoteId == loteId && i.Resultado == EnvioOtMasivoResultado.Fallido).ToList();
        foreach (var i in fallidos)
        {
            i.Resultado = EnvioOtMasivoResultado.Pendiente;
            i.Codigo = null;
            i.Detalle = null;
            i.ProcesadoEn = null;
        }

        return Task.FromResult(fallidos.Count);
    }

    public Task<IReadOnlyList<Guid>> ListQueuedIdsAsync(int top, DateTimeOffset reclaimBefore, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Guid>>(Lotes.Where(l => l.Estado == EnvioOtMasivoEstado.EnCola).Select(l => l.Id).ToList());

    public Task SaveChangesAsync(CancellationToken ct = default) => Task.CompletedTask;
}
