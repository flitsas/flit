using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Seguridad;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>
/// Lo que usa el cliente de IRUC, bajo <c>/api/v1/iruc</c> (política <see cref="PoliticaUsuarioIruc"/>; todo limitado a la
/// compañía del token): <c>POST consultas/{servicio}</c> (HU #14856: 200, 409 sin cupo o sin credencial, 404 no habilitado, 502
/// si el proveedor falla sin descontar), <c>GET consultas/historial</c> (HUs #14857/#14858: fecha, servicio, resultado) y
/// <c>GET reportes</c> (HUs #14860/#14861: el Super Admin ve todas las compañías; los demás solo la suya, 403 si piden otra).
/// </summary>
internal static class ConsultasEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var grupo = app.MapGroup(HabilitacionesEndpoints.Prefijo).RequireAuthorization(PoliticaUsuarioIruc.Nombre);
        grupo.MapPost("/consultas/{servicio}", async (string servicio, ConsultarSolicitud s, HttpContext http, ConsultaServicioHandler h, CancellationToken ct) =>
        {
            var r = await h.EjecutarAsync(Alcance.De(http.User), servicio, s, ct).ConfigureAwait(false);
            var cuerpo = new { r.Mensaje, r.CupoRestante };
            return r.Resultado switch
            {
                ResultadoConsulta.Exitosa => Results.Ok(new { r.Mensaje, r.CupoRestante, datos = r.Datos }),
                ResultadoConsulta.Invalida => Results.BadRequest(cuerpo),
                ResultadoConsulta.ServicioNoDisponible => Results.NotFound(cuerpo),
                ResultadoConsulta.SinCredencial => Results.Conflict(new { codigo = "sin_credencial", r.Mensaje }),
                ResultadoConsulta.CupoAgotado => Results.Conflict(new { codigo = "cupo_agotado", r.Mensaje, r.CupoRestante }),
                ResultadoConsulta.ContadorNoDisponible => Results.Json(cuerpo, statusCode: StatusCodes.Status503ServiceUnavailable),
                _ => Results.Json(cuerpo, statusCode: StatusCodes.Status502BadGateway),
            };
        }).WithName("ConsultarServicioIruc");

        grupo.MapGet("/consultas/historial", async (HttpContext http, HistorialHandler h, Guid? tenantId, DateTimeOffset? desde, DateTimeOffset? hasta,
            string? servicio, string? resultado, int? pagina, int? tamano, CancellationToken ct) =>
            PreciosEndpoints.Resultado(await h.ListarAsync(Alcance.De(http.User), tenantId, desde, hasta, servicio, resultado, pagina ?? 1, tamano ?? 20, ct).ConfigureAwait(false)))
            .WithName("HistorialConsultasIruc");

        grupo.MapGet("/reportes", async (HttpContext http, ReportesHandler h, Guid? tenantId, DateTimeOffset? desde, DateTimeOffset? hasta, CancellationToken ct) =>
            PreciosEndpoints.Resultado(await h.ResumenAsync(Alcance.De(http.User), tenantId, desde, hasta, ct).ConfigureAwait(false)))
            .WithName("ReporteConsumoIruc");
    }
}
