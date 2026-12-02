namespace Flit.Iruc.Api.Catalogo;

/// <summary>El código de servicio ya existe (la base lo rechaza por el índice único).</summary>
public sealed class CodigoServicioDuplicadoException(string codigo)
    : Exception($"Ya existe un servicio con el código '{codigo}'.")
{
    public string Codigo { get; } = codigo;
}

/// <summary>El proveedor indicado no existe.</summary>
public sealed class ProveedorInexistenteException(Guid proveedorId)
    : Exception($"No existe el proveedor '{proveedorId}'.")
{
    public Guid ProveedorId { get; } = proveedorId;
}

/// <summary>Ya existe un proveedor con ese nombre (índice único).</summary>
public sealed class ProveedorDuplicadoException(string nombre)
    : Exception($"Ya existe un proveedor con el nombre '{nombre}'.")
{
    public string Nombre { get; } = nombre;
}

/// <summary>Acceso mínimo al catálogo. No expone IQueryable/DbSet.</summary>
public interface ICatalogoRepositorio
{
    Task AgregarProveedorAsync(Proveedor proveedor, CancellationToken ct);

    /// <exception cref="CodigoServicioDuplicadoException">Código ya usado.</exception>
    /// <exception cref="ProveedorInexistenteException">El proveedor no existe.</exception>
    Task AgregarServicioAsync(ServicioCatalogo servicio, CancellationToken ct);

    /// <summary>
    /// Guarda el proveedor nuevo y su servicio en una sola transacción: si algo falla no queda ninguno de los dos.
    /// </summary>
    /// <exception cref="CodigoServicioDuplicadoException">Código ya usado.</exception>
    /// <exception cref="ProveedorDuplicadoException">Nombre de proveedor ya usado.</exception>
    Task AgregarServicioConProveedorNuevoAsync(Proveedor proveedor, ServicioCatalogo servicio, CancellationToken ct);

    Task<Proveedor?> ObtenerProveedorAsync(Guid id, CancellationToken ct);

    Task<ServicioCatalogo?> ObtenerServicioPorCodigoAsync(string codigo, CancellationToken ct);

    /// <summary>Listado paginado ordenado por código.</summary>
    Task<IReadOnlyList<ServicioCatalogo>> ListarServiciosAsync(int pagina, int tamano, CancellationToken ct);

    /// <summary>Servicios (con su proveedor) por id; los que no existen no aparecen.</summary>
    Task<IReadOnlyList<ServicioCatalogo>> ObtenerServiciosAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct);
}
