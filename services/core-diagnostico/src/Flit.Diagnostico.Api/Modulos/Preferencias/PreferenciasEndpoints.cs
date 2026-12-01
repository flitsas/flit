using Flit.Diagnostico.Api.Plataforma;

namespace Flit.Diagnostico.Api.Modulos.Preferencias;

/// <summary>
/// Preferencia de columnas del Excel del lote (HU #14812, F#14804, ADR-0096), con <c>diagnostico.reportes.descargar</c>:
/// <list type="bullet">
/// <item><c>GET /preferencias/excel-columnas</c>: <see cref="PreferenciaColumnasExcelDto"/> del usuario del token (sin preferencia,
/// <c>guardada=false</c> y todas las columnas).</item>
/// <item><c>PUT /preferencias/excel-columnas</c> <c>{ "columnas": [...] }</c>: guarda y devuelve la preferencia; 400
/// <c>EXCEL_SIN_COLUMNAS</c> o <c>COLUMNA_EXCEL_DESCONOCIDA</c> con <c>campo: "columnas"</c>.</item>
/// </list>
/// Usuario (<c>sub</c>) y empresa salen siempre del token, nunca del cuerpo ni de la ruta.
/// </summary>
internal static class PreferenciasEndpoints
{
    public const string RutaColumnasExcel = "/preferencias/excel-columnas";

    public static void Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        api.MapGet(RutaColumnasExcel, LeerAsync).RequirePermiso(Permisos.ReportesDescargar).WithName("LeerPreferenciaColumnasExcel");
        api.MapPut(RutaColumnasExcel, GuardarAsync).RequirePermiso(Permisos.ReportesDescargar).WithName("GuardarPreferenciaColumnasExcel");
    }

    private static async Task<IResult> LeerAsync(ServicioPreferenciaColumnas servicio, HttpResponse respuesta, CancellationToken ct)
    {
        var preferencia = await servicio.LeerAsync(ct).ConfigureAwait(false);
        respuesta.Headers.CacheControl = "no-store";
        return Results.Ok(preferencia);
    }

    private static async Task<IResult> GuardarAsync(GuardarColumnasRequest? cuerpo, ServicioPreferenciaColumnas servicio, CancellationToken ct) =>
        Results.Ok(await servicio.GuardarAsync(cuerpo?.Columnas, ct).ConfigureAwait(false));
}
