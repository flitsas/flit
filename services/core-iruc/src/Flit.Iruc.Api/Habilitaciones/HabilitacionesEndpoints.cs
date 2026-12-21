using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Seguridad;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>
/// Habilitación de servicios a clientes. Administración (solo Super Admin) bajo <c>/api/v1/iruc/habilitaciones</c>:
/// <c>POST</c> (HU #14847: sin cupo no se guarda), <c>GET ?tenantId=</c> (con estado calculado, HU #14850),
/// <c>PATCH {id}/estado</c> (Activa/Pausada), <c>POST {id}/recargas</c> (HU #14849; exige destinatarios, HU #15185) y
/// <c>GET {id}/recargas/destinatarios</c> (HU #15186). Cliente: <c>GET /api/v1/iruc/servicios</c>,
/// los servicios que puede consultar su compañía (activos y vigentes; los pausados no aparecen).
/// </summary>
internal static class HabilitacionesEndpoints
{
    public const string Prefijo = "/api/v1/iruc";

    public static void Map(IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var admin = app.MapGroup(Prefijo + "/habilitaciones").RequireAuthorization(PoliticaSuperAdmin.Nombre);
        admin.MapPost("", async (HabilitarSolicitud s, HabilitacionesHandler h, HttpContext http, CancellationToken ct) =>
        {
            var r = await h.HabilitarAsync(s, PoliticaSuperAdmin.Usuario(http.User), ct).ConfigureAwait(false);
            return r.Estado == EstadoOperacion.Ok ? Results.Json(r.Valor, statusCode: StatusCodes.Status201Created) : PreciosEndpoints.Resultado(r);
        }).WithName("HabilitarServicioIruc");
        // Compañías con IRUC encendido (de Identidad): alimenta el selector de «Habilitar servicio a un cliente».
        admin.MapGet("/companias", async (ICompaniasPlataforma companias, CancellationToken ct) =>
        {
            try
            {
                var lista = await companias.ListarAsync(ct).ConfigureAwait(false);
                return lista is null
                    ? Results.Problem(title: "La lista de compañías no está configurada.", statusCode: StatusCodes.Status503ServiceUnavailable)
                    : Results.Ok(lista);
            }
            catch (global::Grpc.Core.RpcException)
            {
                return Results.Problem(title: "La lista de compañías no está disponible por ahora.", statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        }).WithName("ListarCompaniasIruc");
        admin.MapGet("", async (Guid? tenantId, int? pagina, int? tamano, HabilitacionesHandler h, CancellationToken ct) =>
            Results.Ok(await h.ListarAsync(tenantId, false, pagina ?? 1, tamano ?? 50, ct).ConfigureAwait(false))).WithName("ListarHabilitacionesIruc");
        admin.MapPatch("/{id:guid}/estado", async (Guid id, CambiarEstadoSolicitud s, HabilitacionesHandler h, HttpContext http, CancellationToken ct) =>
            PreciosEndpoints.Resultado(await h.CambiarEstadoAsync(id, s, PoliticaSuperAdmin.Usuario(http.User), ct).ConfigureAwait(false))).WithName("CambiarEstadoHabilitacionIruc");
        admin.MapPost("/{id:guid}/recargas", async (Guid id, RecargarSolicitud s, HabilitacionesHandler h, HttpContext http, CancellationToken ct) =>
        {
            var r = await h.RecargarAsync(id, s, PoliticaSuperAdmin.Usuario(http.User), ct).ConfigureAwait(false);
            return r.Estado == EstadoOperacion.Ok ? Results.Json(r.Valor, statusCode: StatusCodes.Status201Created) : PreciosEndpoints.Resultado(r);
        }).WithName("RecargarHabilitacionIruc");
        // HU #15186: destinatarios marcados por defecto en el aviso de recarga.
        admin.MapGet("/{id:guid}/recargas/destinatarios", async (Guid id, DestinatariosSugeridosHandler h, CancellationToken ct) =>
            PreciosEndpoints.Resultado(await h.ObtenerAsync(id, ct).ConfigureAwait(false))).WithName("DestinatariosRecargaIruc");

        // HU #14865: credencial propia del cliente ante el proveedor. Solo se escribe; nunca se devuelve.
        app.MapPut(Prefijo + "/clientes/{tenantId:guid}/proveedores/{proveedorId:guid}/credencial",
            async (Guid tenantId, Guid proveedorId, FijarCredencialClienteSolicitud s, CredencialesClienteHandler h, HttpContext http, CancellationToken ct) =>
            {
                var r = await h.FijarAsync(tenantId, proveedorId, s, PoliticaSuperAdmin.Usuario(http.User), ct).ConfigureAwait(false);
                return r.Estado == EstadoOperacion.Ok ? Results.NoContent() : PreciosEndpoints.Resultado(r);
            }).RequireAuthorization(PoliticaSuperAdmin.Nombre).WithName("FijarCredencialClienteIruc");

        // «Mi cupo»: precio, saldo, vencimiento y recargas de la compañía. Solo quien ve dinero (403 con mensaje para los demás).
        app.MapGet(Prefijo + "/habilitaciones/mi-cupo", async (Guid? tenantId, HttpContext http, MiCupoHandler h, CancellationToken ct) =>
            ConsultasEndpoints.ResultadoConMensaje(await h.ObtenerAsync(Alcance.De(http.User), tenantId, ct).ConfigureAwait(false)))
            .RequireAuthorization(PoliticaUsuarioIruc.Nombre).WithName("MiCupoIruc");
        app.MapGet(Prefijo + "/habilitaciones/mi-cupo/recargas",
            async (Guid? tenantId, DateTimeOffset? desde, DateTimeOffset? hasta, int? pagina, int? tamano, HttpContext http, MiCupoHandler h, CancellationToken ct) =>
                ConsultasEndpoints.ResultadoConMensaje(await h.RecargasAsync(Alcance.De(http.User), tenantId, desde, hasta, pagina, tamano, ct).ConfigureAwait(false)))
            .RequireAuthorization(PoliticaUsuarioIruc.Nombre).WithName("RecargasMiCupoIruc");

        app.MapGet(Prefijo + "/servicios", async (Guid? tenantId, HttpContext http, HabilitacionesHandler h, CancellationToken ct) =>
        {
            var (permitido, tenant) = Alcance.De(http.User).Resolver(tenantId);
            if (!permitido)
                return Results.Forbid();
            return Results.Ok(await h.ListarAsync(tenant, true, 1, 100, ct).ConfigureAwait(false));
        }).RequireAuthorization(PoliticaUsuarioIruc.Nombre).WithName("ServiciosHabilitadosIruc");
    }

}
