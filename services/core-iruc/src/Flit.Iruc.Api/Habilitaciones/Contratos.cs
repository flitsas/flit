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
public sealed record RespuestaProveedor(bool Exitosa, string? Cuerpo, int? EstadoHttp);

/// <summary>Llama al proveedor con la credencial del cliente. En pruebas se reemplaza por uno simulado.</summary>
public interface IProveedorConsulta
{
    Task<RespuestaProveedor> ConsultarAsync(Proveedor proveedor, CredencialSecreta? credencial, string dato, CancellationToken ct);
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

    /// <exception cref="CambioConcurrenteException">Otro cambio ganó la carrera (o la habilitación ya existe).</exception>
    Task GuardarAsync(CancellationToken ct);
}

public sealed record FiltroHistorial(DateTimeOffset? Desde, DateTimeOffset? Hasta, string? Servicio, ResultadoConsumo? Resultado, int Pagina, int Tamano);

public sealed record ItemHistorial(
    Guid Id, DateTimeOffset OcurridoEn, string ServicioCodigo, string ServicioNombre, string Usuario, string Origen, string Resultado, decimal PrecioCobrado);

public sealed record FilaReporte(
    Guid TenantId, string Cliente, string Servicio, int Consultas, int Exitosas, int Fallidas, decimal Ingreso, decimal? Costo, decimal? Margen);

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

    Task<IReadOnlyList<FilaReporte>> ReporteAsync(Guid? tenantId, DateTimeOffset desde, DateTimeOffset hasta, bool conMargen, CancellationToken ct);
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
    public static Alcance De(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var usuario = user.FindFirstValue("sub") ?? string.Empty;
        var superAdmin = user.Identity?.IsAuthenticated == true && !PlatformPrincipal.IsService(user) && PlatformPrincipal.IsSuperAdmin(user);
        var tenant = Guid.TryParse(user.FindFirstValue("tenant_id"), out var t) && t != Guid.Empty ? t : (Guid?)null;
        return new Alcance(superAdmin, tenant, usuario);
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
