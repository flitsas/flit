using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Seguridad;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>
/// Plantillas de aviso de cupo, solo Super Admin (HU #14852), bajo <c>/api/v1/iruc/avisos/plantillas</c>: <c>GET {umbral}</c> (80 o
/// 100; la predeterminada si no hay), <c>PUT {umbral}</c> (400 con la variable desconocida) y <c>POST previsualizar</c> (con datos
/// de muestra, sin guardar).
/// </summary>
internal static class AvisosEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var grupo = app.MapGroup(HabilitacionesEndpoints.Prefijo + "/avisos/plantillas").RequireAuthorization(PoliticaSuperAdmin.Nombre);
        grupo.MapGet("/{umbral:int}", async (int umbral, AvisosHandler h, CancellationToken ct) =>
            PreciosEndpoints.Resultado(await h.ObtenerAsync(umbral, ct).ConfigureAwait(false))).WithName("ObtenerPlantillaAvisoIruc");
        grupo.MapPut("/{umbral:int}", async (int umbral, GuardarPlantillaSolicitud s, AvisosHandler h, HttpContext http, CancellationToken ct) =>
            PreciosEndpoints.Resultado(await h.GuardarAsync(umbral, s, PoliticaSuperAdmin.Usuario(http.User), ct).ConfigureAwait(false))).WithName("GuardarPlantillaAvisoIruc");
        grupo.MapPost("/previsualizar", (GuardarPlantillaSolicitud s) =>
            PreciosEndpoints.Resultado(AvisosHandler.Previsualizar(s))).WithName("PrevisualizarPlantillaAvisoIruc");
    }
}
