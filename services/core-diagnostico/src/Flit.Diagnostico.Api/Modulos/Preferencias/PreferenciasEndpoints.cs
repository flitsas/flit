using System.Text.Json;
using Flit.Diagnostico.Api.Plataforma;

namespace Flit.Diagnostico.Api.Modulos.Preferencias;

/// <summary>
/// Preferencia de columnas del Excel del lote (HU #14812, F#14804, ADR-0096), con <c>diagnostico.reportes.descargar</c>:
/// <list type="bullet">
/// <item><c>GET /preferencias/excel-columnas</c>: <see cref="PreferenciaColumnasExcelDto"/> del usuario del token (sin preferencia,
/// <c>guardada=false</c> y todas las columnas).</item>
/// <item><c>PUT /preferencias/excel-columnas</c> <c>{ "columnas": [...] }</c>: guarda y devuelve la preferencia; 400
/// <c>EXCEL_SIN_COLUMNAS</c> o <c>COLUMNA_EXCEL_DESCONOCIDA</c> con <c>campo: "columnas"</c>. Cuerpo de hasta
/// <see cref="MaximoCuerpo"/> bytes (16 KB: 200 códigos de 64 caracteres caben de sobra): uno mayor es 413 <c>CUERPO_MUY_GRANDE</c>
/// sin leer el resto ni guardar (<see cref="CuerpoAcotadoFiltro"/>). Un JSON ilegible cuenta como sin columnas.</item>
/// </list>
/// Usuario (<c>sub</c>) y empresa salen siempre del token, nunca del cuerpo ni de la ruta.
/// </summary>
internal static class PreferenciasEndpoints
{
    public const string RutaColumnasExcel = "/preferencias/excel-columnas";

    /// <summary>Tope del cuerpo del PUT (seguridad, épica #14776).</summary>
    public const int MaximoCuerpo = 16_384;

    public static void Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        api.MapGet(RutaColumnasExcel, LeerAsync).RequirePermiso(Permisos.ReportesDescargar).WithName("LeerPreferenciaColumnasExcel");
        api.MapPut(RutaColumnasExcel, GuardarAsync).RequirePermiso(Permisos.ReportesDescargar).CuerpoAcotado(MaximoCuerpo)
            .Accepts<GuardarColumnasRequest>("application/json").WithName("GuardarPreferenciaColumnasExcel");
    }

    private static async Task<IResult> LeerAsync(ServicioPreferenciaColumnas servicio, HttpResponse respuesta, CancellationToken ct)
    {
        var preferencia = await servicio.LeerAsync(ct).ConfigureAwait(false);
        respuesta.Headers.CacheControl = "no-store";
        return Results.Ok(preferencia);
    }

    private static async Task<IResult> GuardarAsync(HttpRequest request, ServicioPreferenciaColumnas servicio, CancellationToken ct)
    {
        GuardarColumnasRequest? cuerpo;
        await using (var flujo = await CuerpoAcotadoFiltro.LeerAsync(request, MaximoCuerpo, ct).ConfigureAwait(false))
        {
            try
            {
                cuerpo = flujo.Length == 0 ? null : await JsonSerializer.DeserializeAsync<GuardarColumnasRequest>(flujo, JsonSerializerOptions.Web, ct).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                cuerpo = null;
            }
        }

        return Results.Ok(await servicio.GuardarAsync(cuerpo?.Columnas, ct).ConfigureAwait(false));
    }
}
