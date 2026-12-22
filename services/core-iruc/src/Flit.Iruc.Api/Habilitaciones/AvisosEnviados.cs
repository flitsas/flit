using Flit.Iruc.Api.Catalogo;
namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>Cómo viene un aviso de la base: sin direcciones de correo, solo cuántos.</summary>
public sealed record FilaAvisoEnviado(string Tipo, DateTimeOffset Fecha, bool Entregado, int? Correos, string Servicio, string Cliente, Guid TenantId);

/// <summary>Aviso enviado a una compañía. <see cref="Fecha"/> es cuándo salió, o cuándo se generó si aún no sale. Nunca trae correos.</summary>
public sealed record AvisoEnviadoVista(
    string Tipo, string TipoTexto, DateTimeOffset Fecha, bool Entregado, string Estado, int? Correos, string Servicio, string Cliente, Guid TenantId);

public sealed record HistorialAvisos(DateTimeOffset GeneradoEn, DateTimeOffset Desde, DateTimeOffset Hasta, int Total, bool Truncado, IReadOnlyList<AvisoEnviadoVista> Avisos);

public interface IAvisosEnviadosRepositorio
{
    /// <summary>
    /// Avisos de cupo (80 % y 100 %) y de recarga generados en el rango, del más reciente al más antiguo.
    /// <paramref name="tenantId"/> nulo = todas las compañías (solo Super Admin). Dos consultas en total, sin N+1.
    /// </summary>
    Task<IReadOnlyList<FilaAvisoEnviado>> ListarAsync(Guid? tenantId, DateTimeOffset desde, DateTimeOffset hasta, int tope, CancellationToken ct);
}

/// <summary>
/// Historial de avisos enviados (<c>GET /avisos/enviados</c>): cupo al 80 %, cupo agotado y recarga. Solo lo ve quien ve dinero
/// (los avisos de recarga lo revelan). No existe aviso de vencimiento: no se inventa.
/// </summary>
public sealed class AvisosEnviadosHandler(IAvisosEnviadosRepositorio repositorio, TimeProvider reloj)
{
    public const int DiasPorDefecto = 30;
    public const int DiasMaximos = 366;
    public const int Tope = 100;

    public const string TipoCupo80 = "cupo_80";
    public const string TipoCupo100 = "cupo_100";
    public const string TipoRecarga = "recarga";

    public async Task<ResultadoOperacion<HistorialAvisos>> ListarAsync(Alcance quien, Guid? tenantPedido, DateTimeOffset? desde, DateTimeOffset? hasta, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(quien);
        var (permitido, tenant) = quien.Resolver(tenantPedido);
        if (!permitido)
            return ResultadoOperacion<HistorialAvisos>.Falla(EstadoOperacion.Prohibido, "tenantId", "No tienes acceso a esa compañía.");
        if (!quien.VeDinero)
            return ResultadoOperacion<HistorialAvisos>.Falla(EstadoOperacion.Prohibido, "rol", "Solo el administrador de la compañía puede ver los avisos enviados.");

        var ahora = reloj.GetUtcNow();
        var fin = (hasta ?? ahora).ToUniversalTime();
        var inicio = desde?.ToUniversalTime() ?? fin.AddDays(-DiasPorDefecto);
        if (inicio > fin)
            return ResultadoOperacion<HistorialAvisos>.Falla(EstadoOperacion.Invalido, "desde", "La fecha inicial no puede ser posterior a la final.");
        if ((fin - inicio).TotalDays > DiasMaximos)
            return ResultadoOperacion<HistorialAvisos>.Falla(EstadoOperacion.Invalido, "desde", $"El rango máximo es de {DiasMaximos} días.");

        var filas = await repositorio.ListarAsync(tenant, inicio, fin, Tope + 1, ct).ConfigureAwait(false);
        var vistas = filas.OrderByDescending(f => f.Fecha).Take(Tope).Select(Vista).ToList();
        return ResultadoOperacion<HistorialAvisos>.Ok(new HistorialAvisos(ahora, inicio, fin, vistas.Count, filas.Count > Tope, vistas));
    }

    private static AvisoEnviadoVista Vista(FilaAvisoEnviado f) => new(
        f.Tipo, TipoTexto(f.Tipo), f.Fecha, f.Entregado, f.Entregado ? "Entregado" : "Pendiente de entrega", f.Correos, f.Servicio, f.Cliente, f.TenantId);

    private static string TipoTexto(string tipo) => tipo switch
    {
        TipoCupo80 => "Cupo al 80 %",
        TipoCupo100 => "Cupo agotado",
        TipoRecarga => "Recarga de cupo",
        _ => "Aviso",
    };
}
