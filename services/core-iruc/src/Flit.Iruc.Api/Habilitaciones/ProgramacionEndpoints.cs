using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Seguridad;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>
/// Programación del envío de «Mis consultas» (HU #15172), bajo <c>/api/v1/iruc/reportes</c>, solo para el dueño de la consulta:
/// <c>GET|PUT consultas-guardadas/{id}/programacion</c>, <c>POST …/programacion/vista-previa</c> y
/// <c>GET programacion/texto-sugerido</c>.
/// </summary>
internal static class ProgramacionEndpoints
{
    private const string Consulta = "/reportes/consultas-guardadas/{id}";

    public static void Map(IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var grupo = app.MapGroup(HabilitacionesEndpoints.Prefijo).RequireAuthorization(PoliticaUsuarioIruc.Nombre);
        grupo.MapGet("/reportes/programacion/texto-sugerido", () => Results.Ok(new TextoSugeridoVista(TextoSugerido.Asunto, TextoSugerido.Cuerpo)))
            .WithName("TextoSugeridoEnvioIruc");
        grupo.MapGet(Consulta + "/programacion", async (string id, HttpContext http, ProgramacionEnvioHandler h, CancellationToken ct) =>
            PreciosEndpoints.Resultado(await h.ObtenerAsync(Alcance.De(http.User), id, ct).ConfigureAwait(false)))
            .WithName("ObtenerProgramacionConsultaIruc");
        grupo.MapPut(Consulta + "/programacion", async (string id, SolicitudProgramacion s, HttpContext http, ProgramacionEnvioHandler h, CancellationToken ct) =>
            PreciosEndpoints.Resultado(await h.GuardarAsync(Alcance.De(http.User), id, s, ct).ConfigureAwait(false)))
            .WithName("GuardarProgramacionConsultaIruc");
        grupo.MapPost(Consulta + "/programacion/vista-previa", async (string id, SolicitudVistaPrevia s, HttpContext http, ProgramacionEnvioHandler h, CancellationToken ct) =>
            PreciosEndpoints.Resultado(await h.VistaPreviaAsync(Alcance.De(http.User), id, s, ct).ConfigureAwait(false)))
            .WithName("VistaPreviaEnvioIruc");
    }
}
