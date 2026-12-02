using Flit.Iruc.Api.Catalogo;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Iruc.Api.Persistence;

internal sealed class CatalogoRepositorio(IrucDb db) : ICatalogoRepositorio
{
    public async Task AgregarProveedorAsync(Proveedor proveedor, CancellationToken ct)
    {
        db.Proveedores.Add(proveedor);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    public Task AgregarServicioAsync(ServicioCatalogo servicio, CancellationToken ct)
    {
        db.Servicios.Add(servicio);
        return GuardarAsync(null, servicio, ct);
    }

    public Task AgregarServicioConProveedorNuevoAsync(Proveedor proveedor, ServicioCatalogo servicio, CancellationToken ct)
    {
        db.Proveedores.Add(proveedor);
        db.Servicios.Add(servicio);
        return GuardarAsync(proveedor, servicio, ct);
    }

    public Task<Proveedor?> ObtenerProveedorAsync(Guid id, CancellationToken ct) =>
        db.Proveedores.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);

    // Un solo SaveChanges = una sola transacción: proveedor y servicio entran juntos o ninguno.
    private async Task GuardarAsync(Proveedor? proveedorNuevo, ServicioCatalogo servicio, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        {
            Descartar(proveedorNuevo, servicio);
            if (proveedorNuevo is not null && pg.ConstraintName == "uq_providers_name")
                throw new ProveedorDuplicadoException(proveedorNuevo.Nombre);
            throw new CodigoServicioDuplicadoException(servicio.Codigo);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            Descartar(proveedorNuevo, servicio);
            throw new ProveedorInexistenteException(servicio.ProveedorId);
        }
    }

    private void Descartar(Proveedor? proveedorNuevo, ServicioCatalogo servicio)
    {
        db.Entry(servicio).State = EntityState.Detached;
        if (proveedorNuevo is not null)
            db.Entry(proveedorNuevo).State = EntityState.Detached;
    }

    public Task<ServicioCatalogo?> ObtenerServicioPorCodigoAsync(string codigo, CancellationToken ct)
    {
        var cod = ServicioCatalogo.NormalizarCodigo(codigo);
        return db.Servicios.AsNoTracking().Include(s => s.Proveedor)
            .FirstOrDefaultAsync(s => s.Codigo == cod, ct);
    }

    public async Task<IReadOnlyList<ServicioCatalogo>> ListarServiciosAsync(int pagina, int tamano, CancellationToken ct)
    {
        pagina = Math.Max(pagina, 1);
        tamano = Math.Clamp(tamano, 1, 100);
        return await db.Servicios.AsNoTracking()
            .OrderBy(s => s.Codigo)
            .Skip((pagina - 1) * tamano).Take(tamano)
            .ToListAsync(ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ServicioCatalogo>> ObtenerServiciosAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        ids.Count == 0
            ? []
            : await db.Servicios.AsNoTracking().Include(s => s.Proveedor).Where(s => ids.Contains(s.Id)).ToListAsync(ct).ConfigureAwait(false);
}
