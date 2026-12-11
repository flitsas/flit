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
        g.MapGet("/vehiculos", Vehiculos).RequirePermiso(Permisos.ReportesVer);
        g.MapGet("/vehiculos/{placa}", Ficha).RequirePermiso(Permisos.ReportesVer);
        g.MapGet("/conductores", Conductores).RequirePermiso(Permisos.ReportesVer);
    }

    /// <summary>Placas por valor pendiente, 20 por página; el alcance de Gestión (sin fechas, lo pendiente a hoy).</summary>
    private static async Task<IResult> Vehiculos(Guid? empresa, Guid? nit, DateOnly? desde, DateOnly? hasta, int? pagina, UsuarioActual usuario, Capacidades capacidades,
        ServicioReportes reportes, Reloj reloj, CancellationToken ct)
    {
        var a = await ReportesEndpoints.AlcanceAsync(usuario, capacidades, empresa, nit, desde, hasta, reloj, ct).ConfigureAwait(false);
        if (desde is null && hasta is null)
            a = ServicioReportes.SinPeriodo(a.Tenant, a.Nit);
        var vehiculos = await reportes.VehiculosAsync(a, pagina ?? 1, ct).ConfigureAwait(false);
        // §2.4, como /reportes/dp: con «todas», cada empresa que aparece con su nombre queda anotada como lectura del SuperAdmin.
        foreach (var leida in vehiculos.Placas.Where(p => p.EmpresaId is not null).Select(p => p.EmpresaId!.Value).Distinct())
            usuario.AnotarLectura(leida);
        return Results.Ok(vehiculos);
    }

    /// <summary>La historia completa de la placa en el alcance (empresa y NIT), sin periodo; 404 si no tiene comparendos ahí.</summary>
    private static async Task<IResult> Ficha(string placa, Guid? empresa, Guid? nit, int? pagina, UsuarioActual usuario, Capacidades capacidades,
        ServicioReportes reportes, Reloj reloj, CancellationToken ct)
    {
        var a = DeUnaEmpresa(await ReportesEndpoints.AlcanceAsync(usuario, capacidades, empresa, nit, null, null, reloj, ct).ConfigureAwait(false));
        return await reportes.FichaPlacaAsync(a, placa, pagina ?? 1, ct).ConfigureAwait(false) is { } ficha ? Results.Ok(ficha) : Results.NotFound();
    }

    /// <summary>Conductores con dos o más comparendos impuestos en el periodo (por defecto, el mes en curso).</summary>
    private static async Task<IResult> Conductores(Guid? empresa, Guid? nit, DateOnly? desde, DateOnly? hasta, UsuarioActual usuario, Capacidades capacidades,
        ServicioReportes reportes, Reloj reloj, CancellationToken ct)
    {
        var a = DeUnaEmpresa(await ReportesEndpoints.AlcanceAsync(usuario, capacidades, empresa, nit, desde, hasta, reloj, ct).ConfigureAwait(false));
        return Results.Ok(await reportes.ConductoresAsync(a, ct).ConfigureAwait(false));
    }

    /// <summary>
    /// Conductores y ficha de placa llevan datos de personas: el SuperAdmin tiene que elegir la empresa (JULES; como la
    /// bandeja con mismoConductorQue y el informe PDF). Así nada mezcla empresas ni queda una lectura sin anotar (§2.4).
    /// </summary>
    private static Alcance DeUnaEmpresa(Alcance a) =>
        a.Tenant is null ? throw new ReglaException("EMPRESA_REQUERIDA", "Elige una empresa para ver su información.", StatusCodes.Status400BadRequest) : a;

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
