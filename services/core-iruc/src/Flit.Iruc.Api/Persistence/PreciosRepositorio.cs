using Flit.Iruc.Api.Catalogo;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Iruc.Api.Persistence;

internal sealed class PreciosRepositorio(IrucDb db) : IPreciosRepositorio
{
    public Task<PrecioBase?> ObtenerPrecioBaseAsync(Guid servicioId, CancellationToken ct) =>
        db.PreciosBase.FirstOrDefaultAsync(p => p.ServicioId == servicioId, ct);

    public async Task<IReadOnlyList<PlanServicio>> ListarPlanesAsync(Guid servicioId, CancellationToken ct) =>
        await db.Planes.AsNoTracking().Where(p => p.ServicioId == servicioId).OrderBy(p => p.Codigo).Take(200).ToListAsync(ct).ConfigureAwait(false);

    public Task<PlanServicio?> ObtenerPlanAsync(Guid servicioId, string codigo, CancellationToken ct) =>
        db.Planes.FirstOrDefaultAsync(p => p.ServicioId == servicioId && p.Codigo == codigo, ct);

    public void Agregar(PrecioBase precio) => db.PreciosBase.Add(precio);

    public void Agregar(PlanServicio plan) => db.Planes.Add(plan);

    public void Agregar(HistorialPrecio cambio) => db.HistorialPrecios.Add(cambio);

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
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        {
            if (pg.ConstraintName == "uq_service_plans_service_id_code")
            {
                var plan = ex.Entries.Select(e => e.Entity).OfType<PlanServicio>().FirstOrDefault();
                throw new PlanDuplicadoException(plan?.Codigo ?? string.Empty);
            }

            // uq_base_prices_service_id: dos primeras fijaciones a la vez.
            throw new CambioConcurrenteException();
        }
    }

    public async Task<IReadOnlyList<HistorialPrecio>> ListarHistorialAsync(Guid servicioId, int pagina, int tamano, CancellationToken ct)
    {
        pagina = Math.Max(pagina, 1);
        tamano = Math.Clamp(tamano, 1, 100);
        return await db.HistorialPrecios.AsNoTracking()
            .Where(h => h.ServicioId == servicioId)
            .OrderByDescending(h => h.CambiadoEn).ThenByDescending(h => h.Id)
            .Skip((pagina - 1) * tamano).Take(tamano)
            .ToListAsync(ct).ConfigureAwait(false);
    }

    public async Task AgregarCompraAsync(CompraCupos compra, CancellationToken ct)
    {
        db.Compras.Add(compra);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    public Task<CompraCupos?> ObtenerCompraAsync(Guid id, CancellationToken ct) =>
        db.Compras.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct);
}
