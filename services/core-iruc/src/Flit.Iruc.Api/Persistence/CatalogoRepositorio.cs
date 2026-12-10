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

    public async Task AgregarServicioConProveedorNuevoAsync(Proveedor proveedor, ServicioCatalogo servicio, Func<CancellationToken, Task> alConfirmar, CancellationToken ct)
    {
        db.Proveedores.Add(proveedor);
        db.Servicios.Add(servicio);
        // Los duplicados se detectan en SaveChanges, antes de confirmar: así no se llega a registrar ninguna llave.
        await EnTransaccionAsync(async token =>
        {
            await GuardarAsync(proveedor, servicio, token).ConfigureAwait(false);
            await alConfirmar(token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    public async Task GuardarEdicionAsync(ServicioCatalogo servicio, Proveedor? proveedorNuevo, Func<CancellationToken, Task> alConfirmar, CancellationToken ct)
    {
        if (proveedorNuevo is not null)
            db.Proveedores.Add(proveedorNuevo);
        await EnTransaccionAsync(async token =>
        {
            await GuardarAsync(proveedorNuevo, servicio, token).ConfigureAwait(false);
            await alConfirmar(token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    // La estrategia de reintento de Npgsql exige pasar la transacción por ella (si no, EF la rechaza).
    private async Task EnTransaccionAsync(Func<CancellationToken, Task> trabajo, CancellationToken ct)
    {
        var estrategia = db.Database.CreateExecutionStrategy();
        await estrategia.ExecuteAsync(async token =>
        {
            await using var transaccion = await db.Database.BeginTransactionAsync(token).ConfigureAwait(false);
            await trabajo(token).ConfigureAwait(false);
            await transaccion.CommitAsync(token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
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

    public Task<ServicioCatalogo?> ObtenerServicioRastreadoAsync(string codigo, CancellationToken ct)
    {
        var cod = ServicioCatalogo.NormalizarCodigo(codigo);
        return db.Servicios.Include(s => s.Proveedor).FirstOrDefaultAsync(s => s.Codigo == cod, ct);
    }

    public Task ActualizarServicioAsync(ServicioCatalogo servicio, CancellationToken ct) => db.SaveChangesAsync(ct);

    public Task<bool> TieneHabilitacionesAsync(Guid servicioId, CancellationToken ct) =>
        db.Habilitaciones.AnyAsync(h => h.ServicioId == servicioId, ct);

    public Task EliminarServicioAsync(ServicioCatalogo servicio, CancellationToken ct)
    {
        db.Servicios.Remove(servicio);
        return db.SaveChangesAsync(ct);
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

    public async Task<IReadOnlyList<ServicioCatalogo>> ListarServiciosFiltradosAsync(string? categoria, EstadoServicio? estado, int pagina, int tamano, CancellationToken ct)
    {
        pagina = Math.Max(pagina, 1);
        tamano = Math.Clamp(tamano, 1, 100);
        var consulta = db.Servicios.AsNoTracking().Include(s => s.Proveedor).AsQueryable();
        if (!string.IsNullOrWhiteSpace(categoria))
            consulta = consulta.Where(s => s.Categoria == categoria.Trim());
        if (estado is { } e)
            consulta = consulta.Where(s => s.Estado == e);
        return await consulta.OrderBy(s => s.Codigo)
            .Skip((pagina - 1) * tamano).Take(tamano)
            .ToListAsync(ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<string>> CategoriasAsync(CancellationToken ct) =>
        await db.Servicios.AsNoTracking().Select(s => s.Categoria).Distinct().OrderBy(c => c).ToListAsync(ct).ConfigureAwait(false);
}
