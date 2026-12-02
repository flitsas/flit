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

    public async Task AgregarServicioAsync(ServicioCatalogo servicio, CancellationToken ct)
    {
        db.Servicios.Add(servicio);
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.Entry(servicio).State = EntityState.Detached;
            throw new CodigoServicioDuplicadoException(servicio.Codigo);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            db.Entry(servicio).State = EntityState.Detached;
            throw new ProveedorInexistenteException(servicio.ProveedorId);
        }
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
}
