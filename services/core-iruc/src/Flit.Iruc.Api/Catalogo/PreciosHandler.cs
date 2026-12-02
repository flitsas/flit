namespace Flit.Iruc.Api.Catalogo;

/// <summary>Otro cambio se guardó primero sobre el mismo precio; hay que recargar y reintentar.</summary>
public sealed class CambioConcurrenteException() : Exception("El precio cambió mientras se guardaba; recargue e intente de nuevo.");

/// <summary>Ya existe un plan con ese código en el servicio.</summary>
public sealed class PlanDuplicadoException(string codigo) : Exception($"Ya existe un plan con el código '{codigo}' en este servicio.")
{
    public string Codigo { get; } = codigo;
}

/// <summary>Acceso a precios, planes, historial y compras. No expone IQueryable/DbSet.</summary>
public interface IPreciosRepositorio
{
    /// <summary>El precio base del servicio, con seguimiento para poder cambiarlo.</summary>
    Task<PrecioBase?> ObtenerPrecioBaseAsync(Guid servicioId, CancellationToken ct);

    Task<IReadOnlyList<PlanServicio>> ListarPlanesAsync(Guid servicioId, CancellationToken ct);

    /// <summary>El plan con seguimiento para poder cambiarlo.</summary>
    Task<PlanServicio?> ObtenerPlanAsync(Guid servicioId, string codigo, CancellationToken ct);

    void Agregar(PrecioBase precio);

    void Agregar(PlanServicio plan);

    void Agregar(HistorialPrecio cambio);

    /// <summary>Guarda todo lo pendiente en una sola transacción (precio e historial juntos).</summary>
    /// <exception cref="CambioConcurrenteException">Otro cambio ganó la carrera.</exception>
    /// <exception cref="PlanDuplicadoException">Código de plan repetido.</exception>
    Task GuardarAsync(CancellationToken ct);

    /// <summary>Del más reciente al más antiguo.</summary>
    Task<IReadOnlyList<HistorialPrecio>> ListarHistorialAsync(Guid servicioId, int pagina, int tamano, CancellationToken ct);

    Task AgregarCompraAsync(CompraCupos compra, CancellationToken ct);

    Task<CompraCupos?> ObtenerCompraAsync(Guid id, CancellationToken ct);
}

public enum EstadoOperacion
{
    Ok,
    Invalido,
    NoEncontrado,
    Conflicto,

    /// <summary>El usuario no puede ver esos datos (otra compañía).</summary>
    Prohibido,
}

/// <summary>Resultado de una operación de precios: el valor, o el motivo por campo.</summary>
public sealed record ResultadoOperacion<T>(EstadoOperacion Estado, T? Valor, IReadOnlyDictionary<string, string[]> Errores)
{
    internal static ResultadoOperacion<T> Ok(T valor) => new(EstadoOperacion.Ok, valor, new Dictionary<string, string[]>());

    internal static ResultadoOperacion<T> Falla(EstadoOperacion estado, string campo, string motivo) =>
        new(estado, default, new Dictionary<string, string[]> { [campo] = [motivo] });
}

public sealed class FijarPrecioSolicitud
{
    public decimal? Valor { get; init; }
}

public sealed class CrearPlanSolicitud
{
    public string? Codigo { get; init; }
    public string? Nombre { get; init; }
    public int? Cupos { get; init; }
    public decimal? Precio { get; init; }
}

public sealed record PrecioBaseVista(string Servicio, decimal? Valor, string Moneda);

public sealed record PlanVista(string Codigo, string Nombre, int Cupos, decimal Precio, string Moneda, string Estado);

public sealed record PreciosVista(string Servicio, PrecioBaseVista Base, IReadOnlyList<PlanVista> Planes);

public sealed record CambioPrecioVista(Guid Id, string? Plan, decimal? ValorAnterior, decimal ValorNuevo, string CambiadoPor, DateTimeOffset CambiadoEn);

/// <summary>
/// Precio base, planes e historial (HU #14844). Cada cambio de precio guarda quién, cuándo y el valor anterior, en la misma
/// transacción que el cambio (no hay precio sin su registro). El precio vive en su propia tabla: editarlo no toca las compras
/// de cupos ya hechas, que guardan su propia foto de cupos y precio pagado.
/// </summary>
public sealed class PreciosHandler(ICatalogoRepositorio catalogo, IPreciosRepositorio precios, TimeProvider reloj)
{
    public async Task<ResultadoOperacion<PrecioBaseVista>> FijarPrecioBaseAsync(string codigoServicio, FijarPrecioSolicitud solicitud, string usuario, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        if (solicitud.Valor is not { } valor)
            return ResultadoOperacion<PrecioBaseVista>.Falla(EstadoOperacion.Invalido, "valor", "El valor es obligatorio.");
        if (Dinero.Motivo(valor) is { } motivo)
            return ResultadoOperacion<PrecioBaseVista>.Falla(EstadoOperacion.Invalido, "valor", motivo);

        var servicio = await catalogo.ObtenerServicioPorCodigoAsync(codigoServicio, ct).ConfigureAwait(false);
        if (servicio is null)
            return NoExiste<PrecioBaseVista>();

        var ahora = reloj.GetUtcNow();
        var actual = await precios.ObtenerPrecioBaseAsync(servicio.Id, ct).ConfigureAwait(false);
        if (actual is null)
        {
            precios.Agregar(PrecioBase.Crear(servicio.Id, valor, usuario, ahora));
            precios.Agregar(HistorialPrecio.Registrar(servicio.Id, null, null, valor, usuario, ahora));
        }
        else if (actual.Valor != valor)
        {
            var anterior = actual.Cambiar(valor, usuario, ahora);
            precios.Agregar(HistorialPrecio.Registrar(servicio.Id, null, anterior, valor, usuario, ahora));
        }

        return await GuardarAsync(new PrecioBaseVista(servicio.Codigo, valor, Dinero.Moneda), ct).ConfigureAwait(false);
    }

    public async Task<ResultadoOperacion<PlanVista>> CrearPlanAsync(string codigoServicio, CrearPlanSolicitud solicitud, string usuario, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        var servicio = await catalogo.ObtenerServicioPorCodigoAsync(codigoServicio, ct).ConfigureAwait(false);
        if (servicio is null)
            return NoExiste<PlanVista>();

        if (solicitud.Precio is null)
            return ResultadoOperacion<PlanVista>.Falla(EstadoOperacion.Invalido, "precio", "El precio es obligatorio.");

        PlanServicio plan;
        try
        {
            plan = PlanServicio.Crear(servicio.Id, solicitud.Codigo ?? string.Empty, solicitud.Nombre ?? string.Empty,
                solicitud.Cupos ?? 0, solicitud.Precio.Value, usuario, reloj.GetUtcNow());
        }
        catch (ArgumentException ex)
        {
            return ResultadoOperacion<PlanVista>.Falla(EstadoOperacion.Invalido, CampoPlan(ex.ParamName), SinParametro(ex));
        }

        precios.Agregar(plan);
        precios.Agregar(HistorialPrecio.Registrar(servicio.Id, plan.Id, null, plan.Precio, usuario, reloj.GetUtcNow()));
        return await GuardarAsync(Vista(plan), ct).ConfigureAwait(false);
    }

    public async Task<ResultadoOperacion<PlanVista>> CambiarPrecioPlanAsync(string codigoServicio, string codigoPlan, FijarPrecioSolicitud solicitud, string usuario, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        if (solicitud.Valor is not { } valor)
            return ResultadoOperacion<PlanVista>.Falla(EstadoOperacion.Invalido, "valor", "El valor es obligatorio.");
        if (Dinero.Motivo(valor) is { } motivo)
            return ResultadoOperacion<PlanVista>.Falla(EstadoOperacion.Invalido, "valor", motivo);

        var servicio = await catalogo.ObtenerServicioPorCodigoAsync(codigoServicio, ct).ConfigureAwait(false);
        if (servicio is null)
            return NoExiste<PlanVista>();
        var plan = await precios.ObtenerPlanAsync(servicio.Id, PlanServicio.NormalizarCodigo(codigoPlan), ct).ConfigureAwait(false);
        if (plan is null)
            return ResultadoOperacion<PlanVista>.Falla(EstadoOperacion.NoEncontrado, "plan", "El plan no existe en este servicio.");

        if (plan.Precio != valor)
        {
            var ahora = reloj.GetUtcNow();
            var anterior = plan.CambiarPrecio(valor, usuario, ahora);
            precios.Agregar(HistorialPrecio.Registrar(servicio.Id, plan.Id, anterior, valor, usuario, ahora));
        }

        return await GuardarAsync(Vista(plan), ct).ConfigureAwait(false);
    }

    public async Task<ResultadoOperacion<PreciosVista>> ConsultarAsync(string codigoServicio, CancellationToken ct)
    {
        var servicio = await catalogo.ObtenerServicioPorCodigoAsync(codigoServicio, ct).ConfigureAwait(false);
        if (servicio is null)
            return NoExiste<PreciosVista>();

        var baseActual = await precios.ObtenerPrecioBaseAsync(servicio.Id, ct).ConfigureAwait(false);
        var planes = await precios.ListarPlanesAsync(servicio.Id, ct).ConfigureAwait(false);
        return ResultadoOperacion<PreciosVista>.Ok(new PreciosVista(
            servicio.Codigo, new PrecioBaseVista(servicio.Codigo, baseActual?.Valor, Dinero.Moneda), [.. planes.Select(Vista)]));
    }

    public async Task<ResultadoOperacion<IReadOnlyList<CambioPrecioVista>>> HistorialAsync(string codigoServicio, int pagina, int tamano, CancellationToken ct)
    {
        var servicio = await catalogo.ObtenerServicioPorCodigoAsync(codigoServicio, ct).ConfigureAwait(false);
        if (servicio is null)
            return NoExiste<IReadOnlyList<CambioPrecioVista>>();

        var cambios = await precios.ListarHistorialAsync(servicio.Id, pagina, tamano, ct).ConfigureAwait(false);
        var planes = (await precios.ListarPlanesAsync(servicio.Id, ct).ConfigureAwait(false)).ToDictionary(p => p.Id, p => p.Codigo);
        return ResultadoOperacion<IReadOnlyList<CambioPrecioVista>>.Ok([.. cambios.Select(c =>
            new CambioPrecioVista(c.Id, c.PlanId is { } id && planes.TryGetValue(id, out var cod) ? cod : null, c.ValorAnterior, c.ValorNuevo, c.CambiadoPor, c.CambiadoEn))]);
    }

    private async Task<ResultadoOperacion<T>> GuardarAsync<T>(T valor, CancellationToken ct)
    {
        try
        {
            await precios.GuardarAsync(ct).ConfigureAwait(false);
            return ResultadoOperacion<T>.Ok(valor);
        }
        catch (CambioConcurrenteException ex)
        {
            return ResultadoOperacion<T>.Falla(EstadoOperacion.Conflicto, "precio", ex.Message);
        }
        catch (PlanDuplicadoException ex)
        {
            return ResultadoOperacion<T>.Falla(EstadoOperacion.Conflicto, "codigo", ex.Message);
        }
    }

    private static ResultadoOperacion<T> NoExiste<T>() => ResultadoOperacion<T>.Falla(EstadoOperacion.NoEncontrado, "servicio", "El servicio no existe en el catálogo.");

    private static PlanVista Vista(PlanServicio p) => new(p.Codigo, p.Nombre, p.Cupos, p.Precio, p.Moneda, p.Estado.ToString());

    private static string CampoPlan(string? parametro) => parametro switch
    {
        "codigo" => "codigo",
        "nombre" => "nombre",
        "cupos" => "cupos",
        "precio" => "precio",
        _ => parametro ?? "solicitud",
    };

    private static string SinParametro(ArgumentException ex)
    {
        var i = ex.Message.IndexOf(" (Par", StringComparison.Ordinal);
        return i > 0 ? ex.Message[..i] : ex.Message;
    }
}
