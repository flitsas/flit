namespace Flit.Iruc.Api.Catalogo;

/// <summary>
/// Precio pactado con un cliente (tenant) en lugar del precio del catálogo (HU #14845). <see cref="PlanId"/> nulo = reemplaza el
/// precio base del servicio; con valor = reemplaza el precio de ese plan. Un pactado por (servicio, cliente, plan).
/// </summary>
public sealed class PrecioPactado
{
    private PrecioPactado() { }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid ServicioId { get; private set; }
    public Guid? PlanId { get; private set; }
    public decimal Valor { get; private set; }
    public string Moneda { get; private set; } = Dinero.Moneda;
    public DateTimeOffset CreadoEn { get; private set; }
    public string CreadoPor { get; private set; } = string.Empty;
    public DateTimeOffset? ActualizadoEn { get; private set; }
    public string? ActualizadoPor { get; private set; }

    public static PrecioPactado Crear(Guid tenantId, Guid servicioId, Guid? planId, decimal valor, string usuario, DateTimeOffset ahora)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("El cliente es obligatorio.", nameof(tenantId));
        if (servicioId == Guid.Empty)
            throw new ArgumentException("El servicio es obligatorio.", nameof(servicioId));
        Dinero.Validar(valor, nameof(valor));
        if (string.IsNullOrWhiteSpace(usuario))
            throw new ArgumentException("Falta quién pacta el precio.", nameof(usuario));
        return new PrecioPactado
        {
            Id = Guid.CreateVersion7(), TenantId = tenantId, ServicioId = servicioId, PlanId = planId,
            Valor = valor, CreadoEn = ahora, CreadoPor = usuario.Trim(),
        };
    }

    /// <returns>El valor que tenía antes.</returns>
    public decimal Cambiar(decimal nuevo, string usuario, DateTimeOffset ahora)
    {
        Dinero.Validar(nuevo, nameof(nuevo));
        if (string.IsNullOrWhiteSpace(usuario))
            throw new ArgumentException("Falta quién cambia el precio.", nameof(usuario));
        var anterior = Valor;
        Valor = nuevo;
        ActualizadoEn = ahora;
        ActualizadoPor = usuario.Trim();
        return anterior;
    }
}

/// <summary>
/// Cambio de un precio pactado, solo se agrega: valor anterior (nulo la primera vez) y nuevo (nulo si se retiró el pactado).
/// </summary>
public sealed class HistorialPrecioPactado
{
    private HistorialPrecioPactado() { }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid ServicioId { get; private set; }
    public Guid? PlanId { get; private set; }
    public decimal? ValorAnterior { get; private set; }
    public decimal? ValorNuevo { get; private set; }
    public string CambiadoPor { get; private set; } = string.Empty;
    public DateTimeOffset CambiadoEn { get; private set; }

    public static HistorialPrecioPactado Registrar(Guid tenantId, Guid servicioId, Guid? planId, decimal? anterior, decimal? nuevo, string usuario, DateTimeOffset ahora)
    {
        if (string.IsNullOrWhiteSpace(usuario))
            throw new ArgumentException("Falta quién cambia el precio.", nameof(usuario));
        return new HistorialPrecioPactado
        {
            Id = Guid.CreateVersion7(), TenantId = tenantId, ServicioId = servicioId, PlanId = planId,
            ValorAnterior = anterior, ValorNuevo = nuevo, CambiadoPor = usuario.Trim(), CambiadoEn = ahora,
        };
    }
}

public enum OrigenPrecio
{
    /// <summary>El precio pactado con el cliente.</summary>
    Pactado,

    /// <summary>El precio base del servicio.</summary>
    Base,

    /// <summary>El precio del plan.</summary>
    Plan,
}

/// <summary>Cuánto se cobra a un cliente y de dónde sale.</summary>
public sealed record PrecioResuelto(decimal Valor, string Moneda, OrigenPrecio Origen, string? Plan);

public sealed record PrecioPactadoVista(Guid TenantId, string? Plan, decimal Valor, string Moneda);

public sealed record CambioPrecioPactadoVista(string? Plan, decimal? ValorAnterior, decimal? ValorNuevo, string CambiadoPor, DateTimeOffset CambiadoEn);

public sealed class PactarPrecioSolicitud
{
    public decimal? Valor { get; init; }

    /// <summary>Código del plan al que aplica el pactado; vacío = el precio base del servicio.</summary>
    public string? Plan { get; init; }
}

/// <summary>Acceso a precios pactados y su historial. No expone IQueryable/DbSet.</summary>
public interface IPreciosPactadosRepositorio
{
    /// <summary>El pactado con seguimiento (para cambiarlo o retirarlo); <c>null</c> si el cliente no tiene.</summary>
    Task<PrecioPactado?> ObtenerAsync(Guid tenantId, Guid servicioId, Guid? planId, CancellationToken ct);

    void Agregar(PrecioPactado pactado);

    void Retirar(PrecioPactado pactado);

    void Agregar(HistorialPrecioPactado cambio);

    /// <exception cref="CambioConcurrenteException">Otro cambio ganó la carrera.</exception>
    Task GuardarAsync(CancellationToken ct);

    Task<IReadOnlyList<PrecioPactado>> ListarAsync(Guid tenantId, Guid servicioId, CancellationToken ct);

    /// <summary>Del más reciente al más antiguo.</summary>
    Task<IReadOnlyList<HistorialPrecioPactado>> ListarHistorialAsync(Guid tenantId, Guid servicioId, int pagina, int tamano, CancellationToken ct);
}

/// <summary>
/// Precio pactado por cliente (HU #14845): se fija, se retira y se resuelve. Al consultar el precio de un cliente se usa el
/// pactado si existe; si no, el del catálogo (el base, o el del plan). Cada cambio del pactado queda con usuario, fecha y
/// valor anterior.
/// </summary>
public sealed class PreciosPactadosHandler(
    ICatalogoRepositorio catalogo, IPreciosRepositorio precios, IPreciosPactadosRepositorio pactados, TimeProvider reloj)
{
    public async Task<ResultadoOperacion<PrecioPactadoVista>> PactarAsync(string codigoServicio, Guid tenantId, PactarPrecioSolicitud solicitud, string usuario, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        if (tenantId == Guid.Empty)
            return ResultadoOperacion<PrecioPactadoVista>.Falla(EstadoOperacion.Invalido, "cliente", "El cliente es obligatorio.");
        if (solicitud.Valor is not { } valor)
            return ResultadoOperacion<PrecioPactadoVista>.Falla(EstadoOperacion.Invalido, "valor", "El valor es obligatorio.");
        if (Dinero.Motivo(valor) is { } motivo)
            return ResultadoOperacion<PrecioPactadoVista>.Falla(EstadoOperacion.Invalido, "valor", motivo);

        var (servicioId, planId, falla) = await UbicarAsync<PrecioPactadoVista>(codigoServicio, solicitud.Plan, ct).ConfigureAwait(false);
        if (falla is not null)
            return falla;

        var ahora = reloj.GetUtcNow();
        var actual = await pactados.ObtenerAsync(tenantId, servicioId, planId, ct).ConfigureAwait(false);
        if (actual is null)
        {
            pactados.Agregar(PrecioPactado.Crear(tenantId, servicioId, planId, valor, usuario, ahora));
            pactados.Agregar(HistorialPrecioPactado.Registrar(tenantId, servicioId, planId, null, valor, usuario, ahora));
        }
        else if (actual.Valor != valor)
        {
            var anterior = actual.Cambiar(valor, usuario, ahora);
            pactados.Agregar(HistorialPrecioPactado.Registrar(tenantId, servicioId, planId, anterior, valor, usuario, ahora));
        }

        return await GuardarAsync(new PrecioPactadoVista(tenantId, PlanCodigo(solicitud.Plan), valor, Dinero.Moneda), ct).ConfigureAwait(false);
    }

    public async Task<ResultadoOperacion<bool>> RetirarAsync(string codigoServicio, Guid tenantId, string? plan, string usuario, CancellationToken ct)
    {
        var (servicioId, planId, falla) = await UbicarAsync<bool>(codigoServicio, plan, ct).ConfigureAwait(false);
        if (falla is not null)
            return falla;

        var actual = await pactados.ObtenerAsync(tenantId, servicioId, planId, ct).ConfigureAwait(false);
        if (actual is null)
            return ResultadoOperacion<bool>.Falla(EstadoOperacion.NoEncontrado, "precioPactado", "El cliente no tiene un precio pactado para este servicio.");

        pactados.Retirar(actual);
        pactados.Agregar(HistorialPrecioPactado.Registrar(tenantId, servicioId, planId, actual.Valor, null, usuario, reloj.GetUtcNow()));
        return await GuardarAsync(true, ct).ConfigureAwait(false);
    }

    /// <summary>El precio que se le cobra al cliente: el pactado si existe; si no, el base (o el del plan si se pide un plan).</summary>
    public async Task<ResultadoOperacion<PrecioResuelto>> ResolverAsync(string codigoServicio, Guid tenantId, string? plan, CancellationToken ct)
    {
        var servicio = await catalogo.ObtenerServicioPorCodigoAsync(codigoServicio, ct).ConfigureAwait(false);
        if (servicio is null)
            return ResultadoOperacion<PrecioResuelto>.Falla(EstadoOperacion.NoEncontrado, "servicio", "El servicio no existe en el catálogo.");

        Guid? planId = null;
        PlanServicio? planServicio = null;
        if (!string.IsNullOrWhiteSpace(plan))
        {
            planServicio = await precios.ObtenerPlanAsync(servicio.Id, PlanServicio.NormalizarCodigo(plan), ct).ConfigureAwait(false);
            if (planServicio is null)
                return ResultadoOperacion<PrecioResuelto>.Falla(EstadoOperacion.NoEncontrado, "plan", "El plan no existe en este servicio.");
            planId = planServicio.Id;
        }

        var pactado = tenantId == Guid.Empty ? null : await pactados.ObtenerAsync(tenantId, servicio.Id, planId, ct).ConfigureAwait(false);
        if (pactado is not null)
            return ResultadoOperacion<PrecioResuelto>.Ok(new PrecioResuelto(pactado.Valor, pactado.Moneda, OrigenPrecio.Pactado, planServicio?.Codigo));

        if (planServicio is not null)
            return ResultadoOperacion<PrecioResuelto>.Ok(new PrecioResuelto(planServicio.Precio, planServicio.Moneda, OrigenPrecio.Plan, planServicio.Codigo));

        var baseActual = await precios.ObtenerPrecioBaseAsync(servicio.Id, ct).ConfigureAwait(false);
        return baseActual is null
            ? ResultadoOperacion<PrecioResuelto>.Falla(EstadoOperacion.NoEncontrado, "precioBase", "El servicio aún no tiene precio base.")
            : ResultadoOperacion<PrecioResuelto>.Ok(new PrecioResuelto(baseActual.Valor, baseActual.Moneda, OrigenPrecio.Base, null));
    }

    public async Task<ResultadoOperacion<IReadOnlyList<PrecioPactadoVista>>> ListarAsync(string codigoServicio, Guid tenantId, CancellationToken ct)
    {
        var servicio = await catalogo.ObtenerServicioPorCodigoAsync(codigoServicio, ct).ConfigureAwait(false);
        if (servicio is null)
            return ResultadoOperacion<IReadOnlyList<PrecioPactadoVista>>.Falla(EstadoOperacion.NoEncontrado, "servicio", "El servicio no existe en el catálogo.");

        var planes = (await precios.ListarPlanesAsync(servicio.Id, ct).ConfigureAwait(false)).ToDictionary(p => p.Id, p => p.Codigo);
        var lista = await pactados.ListarAsync(tenantId, servicio.Id, ct).ConfigureAwait(false);
        return ResultadoOperacion<IReadOnlyList<PrecioPactadoVista>>.Ok([.. lista.Select(p =>
            new PrecioPactadoVista(p.TenantId, p.PlanId is { } id && planes.TryGetValue(id, out var cod) ? cod : null, p.Valor, p.Moneda))]);
    }

    public async Task<ResultadoOperacion<IReadOnlyList<CambioPrecioPactadoVista>>> HistorialAsync(string codigoServicio, Guid tenantId, int pagina, int tamano, CancellationToken ct)
    {
        var servicio = await catalogo.ObtenerServicioPorCodigoAsync(codigoServicio, ct).ConfigureAwait(false);
        if (servicio is null)
            return ResultadoOperacion<IReadOnlyList<CambioPrecioPactadoVista>>.Falla(EstadoOperacion.NoEncontrado, "servicio", "El servicio no existe en el catálogo.");

        var planes = (await precios.ListarPlanesAsync(servicio.Id, ct).ConfigureAwait(false)).ToDictionary(p => p.Id, p => p.Codigo);
        var cambios = await pactados.ListarHistorialAsync(tenantId, servicio.Id, pagina, tamano, ct).ConfigureAwait(false);
        return ResultadoOperacion<IReadOnlyList<CambioPrecioPactadoVista>>.Ok([.. cambios.Select(c =>
            new CambioPrecioPactadoVista(c.PlanId is { } id && planes.TryGetValue(id, out var cod) ? cod : null, c.ValorAnterior, c.ValorNuevo, c.CambiadoPor, c.CambiadoEn))]);
    }

    private async Task<(Guid ServicioId, Guid? PlanId, ResultadoOperacion<T>? Falla)> UbicarAsync<T>(string codigoServicio, string? plan, CancellationToken ct)
    {
        var servicio = await catalogo.ObtenerServicioPorCodigoAsync(codigoServicio, ct).ConfigureAwait(false);
        if (servicio is null)
            return (Guid.Empty, null, ResultadoOperacion<T>.Falla(EstadoOperacion.NoEncontrado, "servicio", "El servicio no existe en el catálogo."));
        if (string.IsNullOrWhiteSpace(plan))
            return (servicio.Id, null, null);

        var p = await precios.ObtenerPlanAsync(servicio.Id, PlanServicio.NormalizarCodigo(plan), ct).ConfigureAwait(false);
        return p is null
            ? (Guid.Empty, null, ResultadoOperacion<T>.Falla(EstadoOperacion.NoEncontrado, "plan", "El plan no existe en este servicio."))
            : (servicio.Id, p.Id, null);
    }

    private async Task<ResultadoOperacion<T>> GuardarAsync<T>(T valor, CancellationToken ct)
    {
        try
        {
            await pactados.GuardarAsync(ct).ConfigureAwait(false);
            return ResultadoOperacion<T>.Ok(valor);
        }
        catch (CambioConcurrenteException ex)
        {
            return ResultadoOperacion<T>.Falla(EstadoOperacion.Conflicto, "precioPactado", ex.Message);
        }
    }

    private static string? PlanCodigo(string? plan) => string.IsNullOrWhiteSpace(plan) ? null : PlanServicio.NormalizarCodigo(plan);
}
