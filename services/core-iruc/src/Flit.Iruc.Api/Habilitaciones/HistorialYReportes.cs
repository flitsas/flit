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

public sealed record ReportePorUsuario(DateTimeOffset GeneradoEn, DateTimeOffset Desde, DateTimeOffset Hasta, IReadOnlyList<FilaPorUsuario> Filas, TotalesPorUsuario Totales, bool Truncado = false);

/// <summary>
/// <c>GeneradoEn</c> permite a la pantalla decir "actualizado hace N segundos" (HU #14862). Costo y margen solo los ve el Super
/// Admin: para el cliente, el ingreso de FLIT es lo que gastó.
/// </summary>
public sealed record Reporte(DateTimeOffset GeneradoEn, DateTimeOffset Desde, DateTimeOffset Hasta, bool Global, IReadOnlyList<FilaReporte> Filas, TotalesReporte Totales);

public sealed record TotalesFallos(int Consultas, int Exitosas, int Fallidas, decimal TasaExito);

/// <summary>
/// Fallos del periodo. <see cref="PorProveedor"/> y <see cref="MasLenta"/> son nulos salvo para el Super Admin.
/// </summary>
public sealed record ReporteFallos(
    DateTimeOffset GeneradoEn, DateTimeOffset Desde, DateTimeOffset Hasta, bool Global, TotalesFallos Totales, IReadOnlyList<FilaMotivoFallo> PorMotivo,
    IReadOnlyList<FilaServicioFallos> PorServicio, IReadOnlyList<FilaProveedorFallos>? PorProveedor, ConsultaMasLenta? MasLenta,
    IReadOnlyList<FilaServicioDuracion>? PorServicioDuracion = null, IReadOnlyList<FilaProveedorMotivo>? PorProveedorMotivo = null);

public sealed record ReporteProgramacionesFallidas(DateTimeOffset GeneradoEn, int Total, IReadOnlyList<ProgramacionFallida> Programaciones);


/// <summary>
/// Una semana de consumo (lunes a domingo, hora de Colombia). <see cref="Parcial"/>: la semana queda cortada por el rango pedido.
/// <see cref="Costo"/> y <see cref="Margen"/> son nulos salvo para el Super Admin (el cliente no ve el costo de FLIT).
/// </summary>
public sealed record SemanaConsumo(
    DateOnly Semana, DateOnly SemanaFin, bool Parcial, int Consultas, int Exitosas, int Fallidas, decimal Ingreso, decimal? Costo, decimal? Margen);

public sealed record TotalesSerie(int Consultas, int Exitosas, int Fallidas, decimal Ingreso, decimal? Costo, decimal? Margen);

public sealed record SerieSemanal(
    DateTimeOffset GeneradoEn, DateTimeOffset Desde, DateTimeOffset Hasta, bool Global, IReadOnlyList<SemanaConsumo> Semanas, TotalesSerie Totales);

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

    public const int TopeProgramacionesFallidas = 50;

    /// <summary>Envíos programados cuyo último envío del rango falló (solo Super Admin). Nunca lleva correos.</summary>
    public async Task<ResultadoOperacion<ReporteProgramacionesFallidas>> ProgramacionesFallidasAsync(Alcance quien, DateTimeOffset? desde, DateTimeOffset? hasta, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(quien);
        if (!quien.EsSuperAdmin)
            return ResultadoOperacion<ReporteProgramacionesFallidas>.Falla(EstadoOperacion.Prohibido, "rol", "Solo el administrador de FLIT puede ver los envíos fallidos.");
        var ahora = reloj.GetUtcNow();
        var (inicio, fin, error) = Rango(desde, hasta, ahora);
        if (error is not null)
            return ResultadoOperacion<ReporteProgramacionesFallidas>.Falla(EstadoOperacion.Invalido, "desde", error);
        var d = await consumos.ProgramacionesFallidasAsync(inicio, fin, TopeProgramacionesFallidas, ct).ConfigureAwait(false);
        return ResultadoOperacion<ReporteProgramacionesFallidas>.Ok(new ReporteProgramacionesFallidas(ahora, d.Total, d.Programaciones));
    }

    /// <summary>
    /// Consumo por semana (lunes ISO, hora de Colombia) en el rango, con las semanas sin consultas en cero para que la gráfica no
    /// tenga huecos. Solo quien ve dinero; el Super Admin sin compañía ve todas. Costo y margen, solo el Super Admin.
    /// </summary>
    public async Task<ResultadoOperacion<SerieSemanal>> SerieSemanalAsync(Alcance quien, Guid? tenantPedido, DateTimeOffset? desde, DateTimeOffset? hasta, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(quien);
        var (permitido, tenant) = quien.Resolver(tenantPedido);
        if (!permitido)
            return ResultadoOperacion<SerieSemanal>.Falla(EstadoOperacion.Prohibido, "tenantId", "No tienes acceso a esa compañía.");
        if (!quien.VeDinero)
            return ResultadoOperacion<SerieSemanal>.Falla(EstadoOperacion.Prohibido, "rol", "Solo el administrador de la compañía puede ver la serie semanal.");

        var ahora = reloj.GetUtcNow();
        var (inicio, fin, error) = Rango(desde, hasta, ahora);
        if (error is not null)
            return ResultadoOperacion<SerieSemanal>.Falla(EstadoOperacion.Invalido, "desde", error);

        var datos = (await consumos.SerieSemanalAsync(tenant, inicio, fin, ct).ConfigureAwait(false)).ToDictionary(f => f.Semana);
        var primerDia = DateOnly.FromDateTime(inicio.ToOffset(ReglasConsulta.ZonaColombia).DateTime);
        var ultimoDia = DateOnly.FromDateTime(fin.ToOffset(ReglasConsulta.ZonaColombia).DateTime);
        var lunes = primerDia.AddDays(-(((int)primerDia.DayOfWeek + 6) % 7));
        var conCosto = quien.EsSuperAdmin;
        var semanas = new List<SemanaConsumo>();
        for (var l = lunes; l <= ultimoDia; l = l.AddDays(7))
        {
            var f = datos.GetValueOrDefault(l);
            var domingo = l.AddDays(6);
            semanas.Add(new SemanaConsumo(
                l, domingo, l < primerDia || domingo > ultimoDia, f?.Consultas ?? 0, f?.Exitosas ?? 0, (f?.Consultas ?? 0) - (f?.Exitosas ?? 0),
                f?.Ingreso ?? 0m, conCosto ? f?.Costo ?? 0m : null, conCosto ? (f?.Ingreso ?? 0m) - (f?.Costo ?? 0m) : null));
        }

        var totales = new TotalesSerie(
            semanas.Sum(s => s.Consultas), semanas.Sum(s => s.Exitosas), semanas.Sum(s => s.Fallidas), semanas.Sum(s => s.Ingreso),
            conCosto ? semanas.Sum(s => s.Costo ?? 0m) : null, conCosto ? semanas.Sum(s => s.Margen ?? 0m) : null);
        return ResultadoOperacion<SerieSemanal>.Ok(new SerieSemanal(ahora, inicio, fin, tenant is null, semanas, totales));
    }

    /// <summary>
    /// Fallos del periodo: cuántos por motivo y el éxito por servicio. Mismas reglas de compañía que el resumen. Proveedores, su
    /// tiempo de respuesta y la consulta más lenta son solo del Super Admin: el cliente no ve quién es el proveedor ni su latencia.
    /// </summary>
    public async Task<ResultadoOperacion<ReporteFallos>> FallosAsync(Alcance quien, Guid? tenantPedido, DateTimeOffset? desde, DateTimeOffset? hasta, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(quien);
        var (permitido, tenant) = quien.Resolver(tenantPedido);
        if (!permitido)
            return ResultadoOperacion<ReporteFallos>.Falla(EstadoOperacion.Prohibido, "tenantId", "No tienes acceso a esa compañía.");

        var ahora = reloj.GetUtcNow();
        var (inicio, fin, error) = Rango(desde, hasta, ahora);
        if (error is not null)
            return ResultadoOperacion<ReporteFallos>.Falla(EstadoOperacion.Invalido, "desde", error);

        var d = await consumos.FallosAsync(tenant, inicio, fin, conProveedor: quien.EsSuperAdmin, ct).ConfigureAwait(false);
        var consultas = d.Servicios.Sum(s => s.Consultas);
        var exitosas = d.Servicios.Sum(s => s.Exitosas);
        return ResultadoOperacion<ReporteFallos>.Ok(new ReporteFallos(
            ahora, inicio, fin, tenant is null,
            new TotalesFallos(consultas, exitosas, consultas - exitosas, consultas == 0 ? 0m : Math.Round(exitosas * 100m / consultas, 1)),
            d.Motivos, d.Servicios, quien.EsSuperAdmin ? d.Proveedores : null, quien.EsSuperAdmin ? d.MasLenta : null,
            quien.EsSuperAdmin ? d.ServiciosDuracion : null, quien.EsSuperAdmin ? d.ProveedorMotivo : null));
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

        var datos = await consumos.PorUsuarioAsync(tenant, inicio, fin, ct).ConfigureAwait(false);
        return ResultadoOperacion<ReportePorUsuario>.Ok(new ReportePorUsuario(ahora, inicio, fin, datos.Filas, datos.Totales, datos.Truncado));
    }

    // Npgsql solo escribe instantes en UTC: el filtro llega con el desfase de Colombia (-05:00). Ambos extremos son inclusivos:
    // para incluir el día final completo, quien llama envía su último instante (23:59:59.999-05:00).
    internal static (DateTimeOffset Inicio, DateTimeOffset Fin, string? Error) Rango(DateTimeOffset? desde, DateTimeOffset? hasta, DateTimeOffset ahora)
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
