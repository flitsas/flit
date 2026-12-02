using Flit.Iruc.Api.Seguridad;

namespace Flit.Iruc.Api.Catalogo;

/// <summary>Proveedor tal como lo ve quien administra: nunca la credencial, solo si tiene una guardada.</summary>
public sealed record ProveedorRespuesta(Guid Id, string Nombre, string UrlBase, string TipoAutenticacion, bool TieneCredencial);

/// <summary>Resultado de la prueba: nunca repite la credencial ni el cuerpo del proveedor.</summary>
public sealed record PruebaConexionRespuesta(bool Conectado, string Resultado, int? EstadoHttp, string Mensaje);

public sealed record ServicioRespuesta(Guid Id, string Codigo, string Nombre, string Categoria, string Estado, ProveedorRespuesta Proveedor);

/// <summary>
/// Administración del catálogo, solo Super Admin (<see cref="PoliticaSuperAdmin"/>). <c>POST /api/v1/iruc/catalogo/servicios</c>
/// (HU #14839): alta de un servicio con proveedor existente o nuevo. 201 si queda publicado; 400 con el motivo por campo; 409 si el
/// código o el nombre del proveedor ya existen. <c>POST .../proveedores/probar-conexion</c> (HU #14842): llama al proveedor con la
/// credencial recibida sin guardarla; 200 con <c>conectado</c> true/false y el motivo, 400 si los datos no son válidos. Ninguna
/// respuesta incluye la credencial.
/// </summary>
internal static class CatalogoEndpoints
{
    public const string Prefijo = "/api/v1/iruc/catalogo";

    public static void Map(IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var grupo = app.MapGroup(Prefijo).RequireAuthorization(PoliticaSuperAdmin.Nombre);
        grupo.MapPost("/servicios", AltaServicioAsync).WithName("AltaServicioIruc");
        grupo.MapPost("/proveedores/probar-conexion", ProbarConexionAsync).WithName("ProbarConexionProveedorIruc");
    }

    private static async Task<IResult> AltaServicioAsync(AltaServicioSolicitud solicitud, AltaServicioHandler handler, HttpContext http, CancellationToken ct)
    {
        var resultado = await handler.EjecutarAsync(solicitud, PoliticaSuperAdmin.Usuario(http.User), ct).ConfigureAwait(false);
        return resultado.Tipo switch
        {
            ResultadoAltaTipo.Publicado => Results.Json(Respuesta(resultado.Servicio!, resultado.Proveedor!), statusCode: StatusCodes.Status201Created),
            ResultadoAltaTipo.CodigoDuplicado or ResultadoAltaTipo.ProveedorDuplicado =>
                Results.ValidationProblem(Copiar(resultado.Errores), statusCode: StatusCodes.Status409Conflict, title: "El registro ya existe."),
            _ => Results.ValidationProblem(Copiar(resultado.Errores), title: "El servicio no se guardó: revise los datos."),
        };
    }

    private static async Task<IResult> ProbarConexionAsync(ProbarConexionSolicitud solicitud, ProbarConexionHandler handler, CancellationToken ct)
    {
        var resultado = await handler.EjecutarAsync(solicitud, ct).ConfigureAwait(false);
        if (resultado.Tipo == ResultadoPruebaTipo.Invalido)
            return Results.ValidationProblem(Copiar(resultado.Errores), title: "No se pudo probar la conexión: revise los datos.");

        var c = resultado.Conexion!;
        return Results.Ok(new PruebaConexionRespuesta(c.Conectado, c.Tipo.ToString(), c.EstadoHttp, c.Motivo));
    }

    private static Dictionary<string, string[]> Copiar(IReadOnlyDictionary<string, string[]> errores) =>
        errores.ToDictionary(e => e.Key, e => e.Value);

    internal static ServicioRespuesta Respuesta(ServicioCatalogo s, Proveedor p) =>
        new(s.Id, s.Codigo, s.Nombre, s.Categoria, s.Estado.ToString(),
            new ProveedorRespuesta(p.Id, p.Nombre, p.UrlBase, p.TipoAutenticacion.ToString(), p.CredencialCifrada is { Length: > 0 }));
}
