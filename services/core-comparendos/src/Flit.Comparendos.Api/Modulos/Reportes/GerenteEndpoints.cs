using Flit.Comparendos.Api.Modulos.Bandeja;
using Flit.Comparendos.Api.Plataforma;

namespace Flit.Comparendos.Api.Modulos.Reportes;

/// <summary>
/// Reportería para el gerente (Epic #14971): lo nuevo de Reportes. Mismo permiso y mismo alcance que el resto de Reportes
/// (<see cref="ReportesEndpoints.AlcanceAsync"/>: módulo de reportes, empresa, NIT y periodo).
/// </summary>
public static class GerenteEndpoints
{
    public static void Map(RouteGroupBuilder g)
    {
        g.MapGet("/gerente/hallazgos", Hallazgos).RequirePermiso(Permisos.ReportesVer);
        g.MapGet("/gerente/cartera", Cartera).RequirePermiso(Permisos.ReportesVer);
        g.MapGet("/gerente/serie-infraccion", SerieInfraccion).RequirePermiso(Permisos.ReportesVer);
        g.MapGet("/gerente/operacion", Operacion).RequirePermiso(Permisos.ReportesVer);
        g.MapGet("/gerente/dp", Dp).RequirePermiso(Permisos.ReportesVer);
    }

    /// <summary>El alcance de Gestión: sin <c>desde</c> ni <c>hasta</c>, lo pendiente a hoy; con ellos, lo impuesto en el periodo.</summary>
    private static async Task<IResult> Operacion(Guid? empresa, Guid? nit, DateOnly? desde, DateOnly? hasta, UsuarioActual usuario, Capacidades capacidades,
        ServicioReportes reportes, Reloj reloj, CancellationToken ct)
    {
        var a = await ReportesEndpoints.AlcanceAsync(usuario, capacidades, empresa, nit, desde, hasta, reloj, ct).ConfigureAwait(false);
        if (desde is null && hasta is null)
            a = ServicioReportes.SinPeriodo(a.Tenant, a.Nit);
        return Results.Ok(await reportes.OperacionGerenteAsync(a, ct).ConfigureAwait(false));
    }

    /// <summary>El mismo periodo que <c>/reportes/dp</c>.</summary>
    private static async Task<IResult> Dp(Guid? empresa, Guid? nit, DateOnly? desde, DateOnly? hasta, UsuarioActual usuario, Capacidades capacidades,
        ServicioReportes reportes, Reloj reloj, CancellationToken ct)
    {
        var a = await ReportesEndpoints.AlcanceAsync(usuario, capacidades, empresa, nit, desde, hasta, reloj, ct).ConfigureAwait(false);
        return Results.Ok(await reportes.DpGerenteAsync(a, ct).ConfigureAwait(false));
    }

    /// <summary>Hasta 6 hallazgos ya redactados y ordenados; lo pendiente es a hoy y la tendencia mira el mes cerrado a <c>hasta</c>.</summary>
    private static async Task<IResult> Hallazgos(Guid? empresa, Guid? nit, DateOnly? desde, DateOnly? hasta, UsuarioActual usuario, Capacidades capacidades,
        ServicioReportes reportes, ConsultaBandeja bandeja, Reloj reloj, CancellationToken ct)
    {
        var a = await ReportesEndpoints.AlcanceAsync(usuario, capacidades, empresa, nit, desde, hasta, reloj, ct).ConfigureAwait(false);
        return Results.Ok(new { hallazgos = await reportes.HallazgosAsync(a, bandeja, ct).ConfigureAwait(false) });
    }

    private static async Task<IResult> Cartera(Guid? empresa, Guid? nit, DateOnly? desde, DateOnly? hasta, UsuarioActual usuario, Capacidades capacidades,
        ServicioReportes reportes, ConsultaBandeja bandeja, Reloj reloj, CancellationToken ct)
    {
        var a = await ReportesEndpoints.AlcanceAsync(usuario, capacidades, empresa, nit, desde, hasta, reloj, ct).ConfigureAwait(false);
        return Results.Ok(await reportes.CarteraAsync(a, bandeja, ct).ConfigureAwait(false));
    }

    /// <summary>Los 12 meses que terminan en el mes de <c>hasta</c>, por fecha de infracción.</summary>
    private static async Task<IResult> SerieInfraccion(Guid? empresa, Guid? nit, DateOnly? desde, DateOnly? hasta, UsuarioActual usuario, Capacidades capacidades,
        ServicioReportes reportes, Reloj reloj, CancellationToken ct)
    {
        var a = await ReportesEndpoints.AlcanceAsync(usuario, capacidades, empresa, nit, desde, hasta, reloj, ct).ConfigureAwait(false);
        return Results.Ok(new { meses = await reportes.SerieInfraccionAsync(a, ct).ConfigureAwait(false) });
    }
}
