using Flit.Iruc.Api.Catalogo;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Iruc.Api.Persistence;

internal sealed class PreciosPactadosRepositorio(IrucDb db) : IPreciosPactadosRepositorio
{
    public Task<PrecioPactado?> ObtenerAsync(Guid tenantId, Guid servicioId, Guid? planId, CancellationToken ct) =>
        db.PreciosPactados.FirstOrDefaultAsync(p => p.TenantId == tenantId && p.ServicioId == servicioId && p.PlanId == planId, ct);

    public void Agregar(PrecioPactado pactado) => db.PreciosPactados.Add(pactado);

    public void Retirar(PrecioPactado pactado) => db.PreciosPactados.Remove(pactado);

    public void Agregar(HistorialPrecioPactado cambio) => db.HistorialPreciosPactados.Add(cambio);

    public async Task GuardarAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new CambioConcurrenteException();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Dos pactados a la vez para el mismo (cliente, servicio, plan): gana uno, el otro reintenta.
            throw new CambioConcurrenteException();
        }
    }

    public async Task<IReadOnlyList<PrecioPactado>> ListarAsync(Guid tenantId, Guid servicioId, CancellationToken ct) =>
        await db.PreciosPactados.AsNoTracking()
            .Where(p => p.TenantId == tenantId && p.ServicioId == servicioId)
            .OrderBy(p => p.PlanId).Take(200)
            .ToListAsync(ct).ConfigureAwait(false);

    public async Task<IReadOnlyList<HistorialPrecioPactado>> ListarHistorialAsync(Guid tenantId, Guid servicioId, int pagina, int tamano, CancellationToken ct)
    {
        pagina = Math.Max(pagina, 1);
        tamano = Math.Clamp(tamano, 1, 100);
        return await db.HistorialPreciosPactados.AsNoTracking()
            .Where(h => h.TenantId == tenantId && h.ServicioId == servicioId)
            .OrderByDescending(h => h.CambiadoEn).ThenByDescending(h => h.Id)
            .Skip((pagina - 1) * tamano).Take(tamano)
            .ToListAsync(ct).ConfigureAwait(false);
    }
}
