using Flit.Iruc.Api.Catalogo;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>
/// Historial de consultas (HU #14858, parte de servicio): quién consultó, desde dónde y con qué resultado; nunca el dato
/// consultado. Filtra por fecha, servicio y resultado. Cada usuario ve solo su compañía; el Super Admin, la que pida o todas.
/// </summary>
public sealed class HistorialHandler(IConsumosRepositorio consumos)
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
        var items = await consumos.HistorialAsync(tenant, new FiltroHistorial(desde, hasta, codigo, r, pagina, tamano), ct).ConfigureAwait(false);
        return ResultadoOperacion<IReadOnlyList<ItemHistorial>>.Ok(items);
    }
}

public sealed record TotalesReporte(int Consultas, int Exitosas, int Fallidas, decimal Ingreso, decimal? Costo, decimal? Margen);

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
        var fin = hasta ?? ahora;
        var inicio = desde ?? fin.AddDays(-DiasPorDefecto);
        if (inicio > fin)
            return ResultadoOperacion<Reporte>.Falla(EstadoOperacion.Invalido, "desde", "La fecha inicial no puede ser posterior a la final.");
        if ((fin - inicio).TotalDays > DiasMaximos)
            return ResultadoOperacion<Reporte>.Falla(EstadoOperacion.Invalido, "desde", $"El rango máximo es de {DiasMaximos} días.");

        var filas = await consumos.ReporteAsync(tenant, inicio, fin, conMargen: quien.EsSuperAdmin, ct).ConfigureAwait(false);
        var totales = new TotalesReporte(
            filas.Sum(f => f.Consultas), filas.Sum(f => f.Exitosas), filas.Sum(f => f.Fallidas), filas.Sum(f => f.Ingreso),
            quien.EsSuperAdmin ? filas.Sum(f => f.Costo ?? 0m) : null, quien.EsSuperAdmin ? filas.Sum(f => f.Margen ?? 0m) : null);
        return ResultadoOperacion<Reporte>.Ok(new Reporte(ahora, inicio, fin, tenant is null, filas, totales));
    }
}
