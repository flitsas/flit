using System.Security.Claims;
using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Seguridad;
using Flit.Platform.Sdk.Authentication;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>Estado del contador atómico (vive en core-consultas, HU #14848).</summary>
public sealed record CupoContador(bool Existe, long Total, long Consumido);

/// <summary>El contador de cupos no respondió: la operación se rechaza y no se asume nada del cupo.</summary>
public sealed class ContadorNoDisponibleException(string mensaje, Exception? inner = null) : Exception(mensaje, inner);

/// <summary>Cliente del contador atómico de core-consultas. En pruebas se reemplaza por uno en memoria.</summary>
public interface IContadorCupos
{
    Task<CupoContador> FijarTotalAsync(Guid tenantId, string servicio, long total, CancellationToken ct);

    /// <returns>Si se reservó (había cupo) y el estado resultante.</returns>
    Task<(bool Reservado, CupoContador Estado)> ReservarAsync(Guid tenantId, string servicio, CancellationToken ct);

    Task<CupoContador> DevolverAsync(Guid tenantId, string servicio, CancellationToken ct);

    Task<CupoContador> ObtenerAsync(Guid tenantId, string servicio, CancellationToken ct);
}

/// <summary>Respuesta del proveedor a una consulta. El cuerpo solo viaja de vuelta al cliente: no se guarda ni se registra.</summary>
/// <summary>Respuesta del proveedor. <see cref="Mensaje"/> es el motivo para mostrar cuando no fue exitosa (nunca la credencial).</summary>
public sealed record RespuestaProveedor(bool Exitosa, string? Cuerpo, int? EstadoHttp, string? Mensaje = null);

/// <summary>
/// Consulta al proveedor a través de core-consultas, que aplica la credencial de la empresa (ADR-0065). IRUC no ve la credencial.
/// En pruebas se reemplaza por uno simulado.
/// </summary>
public interface IProveedorConsulta
{
    Task<RespuestaProveedor> ConsultarAsync(Proveedor proveedor, ServicioCatalogo servicio, Guid tenantId, string usuario, string dato, CancellationToken ct);

    /// <summary>
    /// La misma consulta al probar un servicio: con <paramref name="credencialPrueba"/> (proveedor aún sin guardar) se usa esa
    /// credencial solo en esta llamada.
    /// </summary>
    Task<RespuestaProveedor> ProbarAsync(Proveedor proveedor, ServicioCatalogo servicio, Guid tenantId, string usuario, string dato, string? credencialPrueba, CancellationToken ct) =>
        ConsultarAsync(proveedor, servicio, tenantId, usuario, dato, ct);
}

/// <summary>Guarda la credencial de una empresa ante un proveedor en core-consultas (cifrada allá; nunca vuelve a IRUC).</summary>
public interface IGuardaCredencialProveedor
{
    Task<(bool Guardada, string Mensaje)> GuardarAsync(Guid tenantId, Guid proveedorId, string credencial, CancellationToken ct);
}

/// <summary>Un correo de aviso ya armado, para una persona.</summary>
public sealed record CorreoAviso(string Plantilla, string Email, string Asunto, string Html, Guid TenantId);

/// <summary>Entrega el aviso a core-notificaciones. Si lanza, el aviso queda pendiente y se reintenta.</summary>
public interface IEmisorAvisos
{
    void Enviar(CorreoAviso correo);
}

public interface IHabilitacionesRepositorio
{
    Task<Habilitacion?> ObtenerAsync(Guid id, CancellationToken ct);

    Task<Habilitacion?> ObtenerAsync(Guid tenantId, Guid servicioId, CancellationToken ct);

    /// <summary><paramref name="tenantId"/> nulo = todas (solo Super Admin).</summary>
    Task<IReadOnlyList<Habilitacion>> ListarAsync(Guid? tenantId, int pagina, int tamano, CancellationToken ct);

    void Agregar(Habilitacion habilitacion);

    void Agregar(Recarga recarga);

    /// <summary>Aviso pendiente de una recarga (HU #15185): se confirma en el mismo guardado que la recarga.</summary>
    void Agregar(AvisoRecarga aviso);

    /// <summary>Recargas de una compañía (ambos extremos inclusivos), la más reciente primero. Devuelve el total que cumple el filtro y el tramo pedido.</summary>
    Task<(int Total, IReadOnlyList<FilaRecarga> Filas)> RecargasAsync(
        Guid tenantId, DateTimeOffset? desde, DateTimeOffset? hasta, int saltar, int tomar, CancellationToken ct);

    /// <summary>Lo cobrado por cada habilitación desde un instante, en una sola consulta (para el ritmo de consumo).</summary>
    Task<IReadOnlyDictionary<Guid, decimal>> GastoDeHabilitacionesAsync(IReadOnlyCollection<Guid> habilitaciones, DateTimeOffset desde, CancellationToken ct);

    /// <summary>
    /// Recargas recientes de todas las compañías (o de una), la más reciente primero, sin quién las registró. Devuelve el total del
    /// rango, hasta <paramref name="tope"/> filas y, aparte, cuántas y de cuánto fueron desde <paramref name="mesDesde"/>.
    /// </summary>
    Task<DatosRecargasRecientes> RecargasRecientesAsync(
        Guid? tenantId, DateTimeOffset desde, DateTimeOffset hasta, DateTimeOffset mesDesde, int tope, CancellationToken ct);

    /// <exception cref="CambioConcurrenteException">Otro cambio ganó la carrera (o la habilitación ya existe).</exception>
    Task GuardarAsync(CancellationToken ct);
}

public sealed record RecargaReciente(DateTimeOffset Fecha, Guid TenantId, string Cliente, string Servicio, decimal Valor, long Consultas);

public sealed record DatosRecargasRecientes(int Total, IReadOnlyList<RecargaReciente> Recargas, decimal TotalMes, int CantidadMes);

public sealed record FilaProveedorMotivo(string Proveedor, string Motivo, string MotivoTexto, int Cantidad);

/// <summary>Un envío programado cuyo último envío del rango falló. Nunca lleva correos.</summary>
public sealed record ProgramacionFallida(Guid ConsultaId, string Nombre, Guid TenantId, string Cliente, DateTimeOffset Fecha, string Estado);

public sealed record DatosProgramacionesFallidas(int Total, IReadOnlyList<ProgramacionFallida> Programaciones);

public sealed record FiltroHistorial(DateTimeOffset? Desde, DateTimeOffset? Hasta, string? Servicio, ResultadoConsumo? Resultado, int Pagina, int Tamano);

/// <summary>
/// Una fila del historial. <see cref="PrecioCobrado"/> es nulo para quien no ve dinero (HU de «dinero solo para el administrador»).
/// <see cref="Desde"/> es el origen en lenguaje normal; <see cref="Origen"/> conserva el valor guardado («web» o «api»).
/// </summary>
public sealed record ItemHistorial(
    Guid Id, DateTimeOffset OcurridoEn, string ServicioCodigo, string ServicioNombre, string Usuario, string Origen, string Resultado, decimal? PrecioCobrado, string NombreUsuario,
    Guid TenantId, string Cliente, string? Placa = null, string? Motivo = null)
{
    public string Desde => OrigenConsumo.Legible(Origen);

    /// <summary>Por qué falló, en español (solo en consultas fallidas; las anteriores al registro del motivo dicen «Sin motivo registrado»).</summary>
    public string? MotivoTexto => string.Equals(Resultado, nameof(ResultadoConsumo.Fallida), StringComparison.Ordinal) ? MotivosFallo.Texto(Motivo) : null;
}

/// <summary>Resumen de fallos del periodo (lo que sale de la base, sin textos): motivos, servicios y, solo para el Super Admin, proveedores.</summary>
public sealed record DatosFallos(
    IReadOnlyList<FilaMotivoFallo> Motivos, IReadOnlyList<FilaServicioFallos> Servicios, IReadOnlyList<FilaProveedorFallos>? Proveedores, ConsultaMasLenta? MasLenta,
    IReadOnlyList<FilaServicioDuracion>? ServiciosDuracion = null, IReadOnlyList<FilaProveedorMotivo>? ProveedorMotivo = null);

/// <summary>Latencia por servicio (solo Super Admin). <see cref="Consultas"/> son las consultas con duración medida; las sin medir no cuentan.</summary>
public sealed record FilaServicioDuracion(string Servicio, int Consultas, int DuracionPromedioMs, int DuracionP95Ms);

/// <summary>Una semana (lunes a domingo, hora de Colombia) de consumo tal como sale de la base.</summary>
public sealed record FilaSemanaDatos(DateOnly Semana, int Consultas, int Exitosas, decimal Ingreso, decimal Costo);

public sealed record FilaMotivoFallo(string Motivo, string MotivoTexto, int Cantidad);

/// <summary><see cref="TasaExito"/> va de 0 a 100 con un decimal.</summary>
public sealed record FilaServicioFallos(string Servicio, int Consultas, int Exitosas, int Fallidas, decimal TasaExito);

/// <summary>Latencia de la llamada al proveedor (solo Super Admin): promedio y percentil 95 de las consultas medidas.</summary>
public sealed record FilaProveedorFallos(
    string Proveedor, int Consultas, int Exitosas, int Fallidas, decimal TasaExito, int? DuracionPromedioMs, int? DuracionP95Ms);

public sealed record ConsultaMasLenta(string Servicio, int DuracionMs, DateTimeOffset OcurridoEn);

/// <summary>Lo que se consultó y lo que respondió el proveedor. Se guarda cifrado; solo se descifra al abrir el detalle.</summary>
public sealed record ContenidoConsulta(string Dato, string? Respuesta, string? Datos);

public sealed record ConsumoDetallado(
    Guid Id, DateTimeOffset OcurridoEn, string ServicioCodigo, string ServicioNombre, Guid TenantId, string Usuario, string NombreUsuario,
    string Origen, string Resultado, decimal PrecioCobrado, byte[]? ContenidoCifrado, string? Placa = null);

/// <summary><see cref="Ingreso"/> (lo que gastó el cliente) es nulo para quien no ve dinero.</summary>
public sealed record FilaReporte(
    Guid TenantId, string Cliente, string Servicio, int Consultas, int Exitosas, int Fallidas, decimal? Ingreso, decimal? Costo, decimal? Margen);

/// <summary>
/// Consumo por usuario: hasta <see cref="TopeUsuarios"/> filas, pero <see cref="Totales"/> suma TODOS los usuarios del periodo
/// y <see cref="Truncado"/> avisa si hubo más filas de las devueltas.
/// </summary>
public sealed record DatosPorUsuario(IReadOnlyList<FilaPorUsuario> Filas, TotalesPorUsuario Totales, bool Truncado)
{
    public const int TopeUsuarios = 1000;
}

/// <summary>Consumo agregado de un usuario en un periodo (reporte «por usuario»).</summary>
public sealed record FilaPorUsuario(string Usuario, string NombreUsuario, int Consultas, int Exitosas, int Fallidas, decimal Gasto);

/// <summary>Una recarga con el servicio al que pertenece. No incluye quién la registró ni costo o margen.</summary>
public sealed record FilaRecarga(
    Guid Id, DateTimeOffset Fecha, string ServicioCodigo, string ServicioNombre, decimal ValorPagado, long Cupos, decimal PrecioUnitario,
    decimal SaldoAnterior, decimal SaldoNuevo);

public interface IConsumosRepositorio
{
    void Agregar(Consumo consumo);

    void Agregar(AvisoCupo aviso);

    /// <summary>¿Ya hay un aviso de este ciclo con umbral igual o mayor? Un aviso al 100 % cubre al del 80 %.</summary>
    Task<bool> ExisteAvisoAsync(Guid habilitacionId, int ciclo, int umbralMinimo, CancellationToken ct);

    Task GuardarAsync(CancellationToken ct);

    /// <summary>Guarda un aviso; si otro proceso lo creó antes (índice único), no hace nada.</summary>
    Task GuardarAvisoAsync(CancellationToken ct);

    /// <summary><paramref name="tenantId"/> nulo = todas las compañías (solo Super Admin).</summary>
    Task<IReadOnlyList<ItemHistorial>> HistorialAsync(Guid? tenantId, FiltroHistorial filtro, CancellationToken ct);

    Task<ConsumoDetallado?> ObtenerDetalleAsync(Guid id, CancellationToken ct);

    /// <summary>
    /// Consulta personalizada (HU #15164): total de coincidencias y el tramo pedido. <paramref name="tenantId"/> nulo = todas las
    /// compañías (solo Super Admin). Nunca lee el contenido cifrado.
    /// </summary>
    Task<(int Total, IReadOnlyList<FilaConsultaPersonalizada> Filas)> BuscarAsync(
        Guid? tenantId, CriterioConsulta criterio, int saltar, int tomar, CancellationToken ct);

    /// <summary>Suma de lo cobrado en TODAS las filas que cumplen el criterio (no solo la página).</summary>
    Task<decimal> TotalCobradoAsync(Guid? tenantId, CriterioConsulta criterio, CancellationToken ct);

    /// <summary>Suma del costo del proveedor en TODAS las filas que cumplen el criterio (solo Super Admin).</summary>
    Task<decimal> TotalCostoAsync(Guid? tenantId, CriterioConsulta criterio, CancellationToken ct);

    /// <summary>
    /// Usuarios que han consultado (si <paramref name="conUsuarios"/>) y proveedores usados (si <paramref name="conProveedores"/>),
    /// para los desplegables de filtro. <paramref name="tenantId"/> nulo = todas las compañías (solo Super Admin). Topes de 500.
    /// </summary>
    Task<(IReadOnlyList<OpcionUsuario> Usuarios, IReadOnlyList<OpcionTexto> Proveedores)> OpcionesAsync(
        Guid? tenantId, bool conUsuarios, bool conProveedores, CancellationToken ct);

    /// <summary>
    /// Fallos y latencia del periodo. <paramref name="tenantId"/> nulo = todas las compañías (solo Super Admin);
    /// <paramref name="conProveedor"/> agrega proveedores, su latencia y la consulta más lenta (solo Super Admin).
    /// </summary>
    /// <summary>
    /// Consumo por semana ISO (lunes, hora de Colombia) en una sola consulta; solo trae las semanas con consultas.
    /// <paramref name="tenantId"/> nulo = todas las compañías (solo Super Admin).
    /// </summary>
    Task<IReadOnlyList<FilaSemanaDatos>> SerieSemanalAsync(Guid? tenantId, DateTimeOffset desde, DateTimeOffset hasta, CancellationToken ct);

    /// <summary>Programaciones cuyo último envío (enviado o fallido) del rango quedó fallido; <paramref name="tope"/> filas y el total. Una consulta.</summary>
    Task<DatosProgramacionesFallidas> ProgramacionesFallidasAsync(DateTimeOffset desde, DateTimeOffset hasta, int tope, CancellationToken ct);

    Task<DatosFallos> FallosAsync(Guid? tenantId, DateTimeOffset desde, DateTimeOffset hasta, bool conProveedor, CancellationToken ct);

    Task<IReadOnlyList<FilaReporte>> ReporteAsync(Guid? tenantId, DateTimeOffset desde, DateTimeOffset hasta, bool conMargen, CancellationToken ct);

    /// <summary>Consultas, resultado y gasto por usuario en el rango (ambos extremos inclusivos).</summary>
    Task<DatosPorUsuario> PorUsuarioAsync(Guid? tenantId, DateTimeOffset desde, DateTimeOffset hasta, CancellationToken ct);

    /// <summary>Gasto cobrado por habilitación desde un instante (para el ritmo de consumo de «Mi cupo»).</summary>
    Task<IReadOnlyDictionary<Guid, decimal>> GastoPorHabilitacionAsync(Guid tenantId, DateTimeOffset desde, CancellationToken ct);
}

public interface IAvisosRepositorio
{
    Task<PlantillaAviso?> ObtenerPlantillaAsync(int umbral, CancellationToken ct);

    void Agregar(PlantillaAviso plantilla);

    Task<IReadOnlyList<AvisoCupo>> PendientesAsync(DateTimeOffset ahora, int maximo, CancellationToken ct);

    Task<Habilitacion?> ObtenerHabilitacionAsync(Guid id, CancellationToken ct);

    Task<ServicioCatalogo?> ObtenerServicioAsync(Guid id, CancellationToken ct);

    Task GuardarAsync(CancellationToken ct);
}

public interface ICredencialesClienteRepositorio
{
    Task<CredencialCliente?> ObtenerAsync(Guid tenantId, Guid proveedorId, CancellationToken ct);

    void Agregar(CredencialCliente credencial);

    /// <exception cref="CambioConcurrenteException">Otro proceso la creó a la vez.</exception>
    Task GuardarAsync(CancellationToken ct);
}

/// <summary>
/// Quién pregunta y qué compañías puede ver. El Super Admin de FLIT ve todas; cualquier otro usuario, solo la de su token
/// (<c>tenant_id</c>). Un usuario sin compañía no ve nada.
/// </summary>
public sealed record Alcance(bool EsSuperAdmin, Guid? TenantId, string Usuario)
{
    /// <summary>Nombre para mostrar en el historial: el del token si lo trae; si no, vacío (el historial muestra la compañía).</summary>
    public string NombreVisible { get; init; } = string.Empty;

    /// <summary>Administrador de su compañía (rol <c>AdminCompany</c>). Un token de servicio nunca lo es.</summary>
    public bool EsAdminCompania { get; init; }

    /// <summary>
    /// Quien puede ver precios, recargas, gasto y consumo por usuario: el Super Admin y el administrador de la compañía.
    /// Cualquier otro usuario nunca recibe valores en dinero.
    /// </summary>
    public bool VeDinero => EsSuperAdmin || EsAdminCompania;

    public const string RolAdminCompania = "AdminCompany";

    /// <summary>Administrador de IRUC de la compañía: mismo criterio que la gestión de integraciones (claim <c>role_code</c>).</summary>
    public const string RolAdminIruc = "admin_iruc";

    public static Alcance De(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var usuario = user.FindFirstValue("sub") ?? string.Empty;
        var superAdmin = user.Identity?.IsAuthenticated == true && !PlatformPrincipal.IsService(user) && PlatformPrincipal.IsSuperAdmin(user);
        var tenant = Guid.TryParse(user.FindFirstValue("tenant_id"), out var t) && t != Guid.Empty ? t : (Guid?)null;
        var nombre = user.FindFirstValue("name")
            ?? string.Join(" ", new[] { user.FindFirstValue("given_name"), user.FindFirstValue("family_name") }.Where(x => !string.IsNullOrWhiteSpace(x)))
            ?? string.Empty;
        if (string.IsNullOrWhiteSpace(nombre)) nombre = user.FindFirstValue("preferred_username") ?? user.FindFirstValue("email") ?? string.Empty;
        var servicio = user.Identity?.IsAuthenticated != true || PlatformPrincipal.IsService(user);
        // Ambos roles dan el mismo alcance; un token de servicio (svc-…) nunca lo es.
        var adminCompania = !servicio && user.Claims.Any(c => (c.Type == "role" || c.Type == "role_code")
            && (string.Equals(c.Value, RolAdminCompania, StringComparison.OrdinalIgnoreCase) || string.Equals(c.Value, RolAdminIruc, StringComparison.OrdinalIgnoreCase)));
        return new Alcance(superAdmin, tenant, usuario) { NombreVisible = nombre.Trim(), EsAdminCompania = adminCompania };
    }

    /// <summary>Puede operar como usuario de un cliente: autenticado, con compañía (o Super Admin).</summary>
    public bool Valido => !string.IsNullOrEmpty(Usuario) && (EsSuperAdmin || TenantId is not null);

    /// <summary>
    /// La compañía sobre la que se opera. El Super Admin ve la que pida o, si no pide ninguna, todas (<c>Tenant</c> nulo). Cualquier
    /// otro usuario solo la suya: si pide otra, <c>Permitido</c> es falso y la API no devuelve datos.
    /// </summary>
    public (bool Permitido, Guid? Tenant) Resolver(Guid? pedida)
    {
        if (EsSuperAdmin)
            return (true, pedida);
        if (TenantId is null)
            return (false, null);
        return pedida is { } p && p != TenantId ? (false, null) : (true, TenantId);
    }
}
