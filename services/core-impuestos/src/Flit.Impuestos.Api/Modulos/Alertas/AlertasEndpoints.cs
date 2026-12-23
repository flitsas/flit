using System.Globalization;
using Flit.Impuestos.Api.Modulos.Backoffice;
using Flit.Impuestos.Api.Modulos.Comun;
using Flit.Impuestos.Api.Modulos.Configuracion;
using Flit.Impuestos.Api.Modulos.Credenciales;
using Flit.Impuestos.Api.Modulos.Liquidaciones;
using Flit.Impuestos.Api.Plataforma;

namespace Flit.Impuestos.Api.Modulos.Alertas;

/// <summary>
/// <c>GET /alertas</c> y <c>GET /alertas/contador</c> (HU #14959 G4, G6): permiso propio <c>impuestos.alertas.ver</c>, paginado (100
/// por página como máximo) y filtro por tipo.
/// </summary>
/// <example>
/// <code>
/// AlertasEndpoints.Map(api);
/// </code>
/// </example>
internal static class AlertasEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/alertas", ListarAsync).RequirePermiso(Permisos.AlertasVer).SinCacheEnRespuesta().WithName("AlertasImpuestos");
        api.MapGet("/alertas/contador", ContarAsync).RequirePermiso(Permisos.AlertasVer).SinCacheEnRespuesta().WithName("ContadorAlertasImpuestos");
    }

    private static async Task<IResult> ListarAsync(
        HttpContext http, UsuarioActual usuario, ServicioConfiguracion configuracion, AmbitoDeLaEmpresa ambito, AuditoriaLecturaBackoffice auditoria,
        AlmacenCredenciales almacen, TimeProvider reloj, CancellationToken ct)
    {
        var q = http.Request.Query;
        var tipo = q["tipo"].Count == 0 || string.IsNullOrEmpty(q["tipo"][0]) ? null : q["tipo"][0];
        if (tipo is not (null or ServicioAlertas.ErrorReciente or ServicioAlertas.ReprocesoDetenido or ServicioAlertas.ReciboPorVencer or ServicioAlertas.RachaFallas))
            throw ErroresLiquidaciones.Filtro("tipo");
        var page = Entero(q, "page", 1, int.MaxValue);
        var pageSize = Entero(q, "pageSize", 20, 100);
        var (empresa, _) = await LiquidacionesEndpoints.EmpresaDeLecturaAsync(q[EmpresaExplicita.Parametro], usuario, configuracion, ambito, auditoria, ct).ConfigureAwait(false);
        await using var db = almacen.ContextoDe(empresa);
        var alertas = await ServicioAlertas.CalcularAsync(db, empresa, reloj.GetUtcNow(), ct, tipo).ConfigureAwait(false);
        return Results.Ok(new PaginaAlertasDto([.. alertas.Skip((page - 1) * pageSize).Take(pageSize)], alertas.Count, page, pageSize));
    }

    private static async Task<IResult> ContarAsync(
        HttpContext http, UsuarioActual usuario, ServicioConfiguracion configuracion, AmbitoDeLaEmpresa ambito, AuditoriaLecturaBackoffice auditoria,
        AlmacenCredenciales almacen, TimeProvider reloj, CancellationToken ct)
    {
        var (empresa, _) = await LiquidacionesEndpoints.EmpresaDeLecturaAsync(http.Request.Query[EmpresaExplicita.Parametro], usuario, configuracion, ambito, auditoria, ct).ConfigureAwait(false);
        await using var db = almacen.ContextoDe(empresa);
        var alertas = await ServicioAlertas.CalcularAsync(db, empresa, reloj.GetUtcNow(), ct).ConfigureAwait(false);
        return Results.Ok(new { abiertas = alertas.Count });
    }

    private static int Entero(IQueryCollection q, string campo, int porDefecto, int maximo)
    {
        var v = q[campo];
        if (v.Count == 0 || string.IsNullOrEmpty(v[0]))
            return porDefecto;
        return v.Count == 1 && int.TryParse(v[0], NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= 1 && n <= maximo
            ? n : throw ErroresLiquidaciones.Filtro(campo);
    }
}
