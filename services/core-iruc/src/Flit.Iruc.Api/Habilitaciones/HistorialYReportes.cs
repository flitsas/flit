using System.Security.Cryptography;
using System.Text.Json;
using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Seguridad;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>
/// Historial de consultas (HU #14858, parte de servicio): quién consultó, desde dónde y con qué resultado; nunca el dato
/// consultado solo se ve en el detalle, descifrado al pedirlo. Filtra por fecha, servicio y resultado. Cada usuario ve solo su compañía; el Super Admin, la que pida o todas.
/// </summary>
public sealed class HistorialHandler(IConsumosRepositorio consumos, ICifradorCredenciales cifrador)
{
    public async Task<ResultadoOperacion<IReadOnlyList<ItemHistorial>>> ListarAsync(
        Alcance quien, Guid? tenantPedido, DateTimeOffset? desde, DateTimeOffset? hasta, string? servicio, string? resultado, int pagina, int tamano, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(quien);
        var (permitido, tenant) = quien.Resolver(tenantPedido);
        if (!permitido)
            return ResultadoOperacion<IReadOnlyList<ItemHistorial>>.Falla(EstadoOperacion.Prohibido, "tenantId", "No tiene acceso a esa compañía.");
        if (desde is { } d && hasta is { } h && d > h)
            return ResultadoOperacion<IReadOnlyList<ItemHistorial>>.Falla(EstadoOperacion.Invalido, "desde", "La fecha inicial no puede ser posterior a la final.");

        ResultadoConsumo? r = null;
        if (!string.IsNullOrWhiteSpace(resultado))
        {
            if (!Enum.TryParse<ResultadoConsumo>(resultado, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
                return ResultadoOperacion<IReadOnlyList<ItemHistorial>>.Falla(EstadoOperacion.Invalido, "resultado", "El resultado debe ser Exitosa o Fallida.");
            r = parsed;
        }

        var codigo = string.IsNullOrWhiteSpace(servicio) ? null : ServicioCatalogo.NormalizarCodigo(servicio);
        var items = await consumos.HistorialAsync(tenant, new FiltroHistorial(desde?.ToUniversalTime(), hasta?.ToUniversalTime(), codigo, r, pagina, tamano), ct).ConfigureAwait(false);
        // Quien no ve dinero nunca recibe lo cobrado: el valor viaja nulo.
        return ResultadoOperacion<IReadOnlyList<ItemHistorial>>.Ok(quien.VeDinero ? items : [.. items.Select(i => i with { PrecioCobrado = null })]);
    }

    /// <summary>Detalle de una consulta: el dato y la respuesta se descifran solo aquí. Cada usuario ve solo su compañía.</summary>
    public async Task<ResultadoOperacion<DetalleConsulta>> DetalleAsync(Alcance quien, Guid id, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(quien);
        var c = await consumos.ObtenerDetalleAsync(id, ct).ConfigureAwait(false);
        if (c is null)
            return ResultadoOperacion<DetalleConsulta>.Falla(EstadoOperacion.NoEncontrado, "id", "La consulta no existe.");
        var (permitido, _) = quien.Resolver(c.TenantId);
        if (!permitido)
            return ResultadoOperacion<DetalleConsulta>.Falla(EstadoOperacion.Prohibido, "id", "No tiene acceso a esa consulta.");
        return ResultadoOperacion<DetalleConsulta>.Ok(new DetalleConsulta(
            c.Id, c.OcurridoEn, c.ServicioCodigo, c.ServicioNombre, c.Usuario, c.NombreUsuario, c.Origen, c.Resultado, quien.VeDinero ? c.PrecioCobrado : null, Descifrar(c), c.Placa));
    }

    private ContenidoConsulta? Descifrar(ConsumoDetallado c)
    {
        if (c.ContenidoCifrado is null)
            return null;
        try
        {
            return JsonSerializer.Deserialize<ContenidoConsulta>(cifrador.Descifrar(c.ContenidoCifrado, $"consumo:{c.Id:D}"));
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}

public sealed record DetalleConsulta(
    Guid Id, DateTimeOffset OcurridoEn, string ServicioCodigo, string ServicioNombre, string Usuario, string NombreUsuario,
    string Origen, string Resultado, decimal? PrecioCobrado, ContenidoConsulta? Contenido, string? Placa = null)
{
    public string Desde => OrigenConsumo.Legible(Origen);
}

/// <summary><see cref="Ingreso"/> (el gasto del cliente) es nulo para quien no ve dinero.</summary>
public sealed record TotalesReporte(int Consultas, int Exitosas, int Fallidas, decimal? Ingreso, decimal? Costo, decimal? Margen);

public sealed record TotalesPorUsuario(int Consultas, int Exitosas, int Fallidas, decimal Gasto);

public sealed record ReportePorUsuario(DateTimeOffset GeneradoEn, DateTimeOffset Desde, DateTimeOffset Hasta, IReadOnlyList<FilaPorUsuario> Filas, TotalesPorUsuario Totales);

/// <summary>
/// <c>GeneradoEn</c> permite a la pantalla decir "actualizado hace N segundos" (HU #14862). Costo y margen solo los ve el Super
/// Admin: para el cliente, el ingreso de FLIT es lo que gastó.
/// </summary>
public sealed record Reporte(DateTimeOffset GeneradoEn, DateTimeOffset Desde, DateTimeOffset Hasta, bool Global, IReadOnlyList<FilaReporte> Filas, TotalesReporte Totales);

/// <summary>
/// Reportes de consumo, ingreso y margen (HUs #14860 y #14861). Alcance por rol: el Super Admin ve todas las compañías (o la que
/// filtre); cualquier otro usuario, solo la suya, y si pide otra la API responde 403 sin datos.
/// </summary>
public sealed class ReportesHandler(IConsumosRepositorio consumos, TimeProvider reloj)
{
    public const int DiasPorDefecto = 30;
    public const int DiasMaximos = 366;

    public async Task<ResultadoOperacion<Reporte>> ResumenAsync(Alcance quien, Guid? tenantPedido, DateTimeOffset? desde, DateTimeOffset? hasta, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(quien);
        var (permitido, tenant) = quien.Resolver(tenantPedido);
        if (!permitido)
            return ResultadoOperacion<Reporte>.Falla(EstadoOperacion.Prohibido, "tenantId", "No tiene acceso a esa compañía.");

        var ahora = reloj.GetUtcNow();
        var (inicio, fin, error) = Rango(desde, hasta, ahora);
        if (error is not null)
            return ResultadoOperacion<Reporte>.Falla(EstadoOperacion.Invalido, "desde", error);

        var filas = await consumos.ReporteAsync(tenant, inicio, fin, conMargen: quien.EsSuperAdmin, ct).ConfigureAwait(false);
        // Sin rol de administrador no sale ningún valor en dinero, ni por fila ni en los totales.
        var totales = new TotalesReporte(
            filas.Sum(f => f.Consultas), filas.Sum(f => f.Exitosas), filas.Sum(f => f.Fallidas), quien.VeDinero ? filas.Sum(f => f.Ingreso ?? 0m) : null,
            quien.EsSuperAdmin ? filas.Sum(f => f.Costo ?? 0m) : null, quien.EsSuperAdmin ? filas.Sum(f => f.Margen ?? 0m) : null);
        IReadOnlyList<FilaReporte> visibles = quien.VeDinero ? filas : [.. filas.Select(f => f with { Ingreso = null, Costo = null, Margen = null })];
        return ResultadoOperacion<Reporte>.Ok(new Reporte(ahora, inicio, fin, tenant is null, visibles, totales));
    }

    /// <summary>
    /// Consumo por usuario en el rango (mismo alcance y mismo rango que el resumen). Solo para quien ve dinero: trae el gasto.
    /// </summary>
    public async Task<ResultadoOperacion<ReportePorUsuario>> PorUsuarioAsync(Alcance quien, Guid? tenantPedido, DateTimeOffset? desde, DateTimeOffset? hasta, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(quien);
        var (permitido, tenant) = quien.Resolver(tenantPedido);
        if (!permitido)
            return ResultadoOperacion<ReportePorUsuario>.Falla(EstadoOperacion.Prohibido, "tenantId", "No tienes acceso a esa compañía.");
        if (!quien.VeDinero)
            return ResultadoOperacion<ReportePorUsuario>.Falla(EstadoOperacion.Prohibido, "rol", "Solo el administrador de la compañía puede ver el consumo por usuario.");

        var ahora = reloj.GetUtcNow();
        var (inicio, fin, error) = Rango(desde, hasta, ahora);
        if (error is not null)
            return ResultadoOperacion<ReportePorUsuario>.Falla(EstadoOperacion.Invalido, "desde", error);

        var filas = await consumos.PorUsuarioAsync(tenant, inicio, fin, ct).ConfigureAwait(false);
        var totales = new TotalesPorUsuario(filas.Sum(f => f.Consultas), filas.Sum(f => f.Exitosas), filas.Sum(f => f.Fallidas), filas.Sum(f => f.Gasto));
        return ResultadoOperacion<ReportePorUsuario>.Ok(new ReportePorUsuario(ahora, inicio, fin, filas, totales));
    }

    // Npgsql solo escribe instantes en UTC: el filtro llega con el desfase de Colombia (-05:00). Ambos extremos son inclusivos:
    // para incluir el día final completo, quien llama envía su último instante (23:59:59.999-05:00).
    private static (DateTimeOffset Inicio, DateTimeOffset Fin, string? Error) Rango(DateTimeOffset? desde, DateTimeOffset? hasta, DateTimeOffset ahora)
    {
        var fin = (hasta ?? ahora).ToUniversalTime();
        var inicio = desde?.ToUniversalTime() ?? fin.AddDays(-DiasPorDefecto);
        if (inicio > fin)
            return (inicio, fin, "La fecha inicial no puede ser posterior a la final.");
        if ((fin - inicio).TotalDays > DiasMaximos)
            return (inicio, fin, $"El rango máximo es de {DiasMaximos} días.");
        return (inicio, fin, null);
    }
}
