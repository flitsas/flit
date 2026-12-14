using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Seguridad;

namespace Flit.Iruc.Api.Integraciones;

/// <summary>
/// Épica #14780 — clientes de API de IRUC por compañía, solo para el Super Admin de FLIT (<see cref="PoliticaSuperAdmin"/>).
/// Las rutas viven en core-iruc para que la pantalla «Integración API» del producto IRUC no dependa del token de IRUC en
/// core-api (que no lo acepta fuera de las rutas comunes). Todo se reenvía a core-api con <see cref="IIntegracionesApi"/>.
/// </summary>
public static class IntegracionesIrucEndpoints
{
    public const string Prefijo = "/api/v1/iruc/integraciones/companias/{companyId:guid}/external-integrations";

    public static void Map(IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        // Super Admin de FLIT (cualquier compañía) o admin de IRUC de esa misma compañía (sus propios clientes).
        // El filtro aplica a todas las rutas del grupo: nadie más puede leer ni cambiar clientes de otra compañía.
        var grupo = app.MapGroup(Prefijo)
            .RequireAuthorization(PoliticaUsuarioIruc.Nombre)
            .AddEndpointFilter(async (ctx, siguiente) =>
            {
                var companyId = Guid.TryParse(ctx.HttpContext.GetRouteValue("companyId")?.ToString(), out var id) ? id : Guid.Empty;
                if (!PuedeGestionarIntegraciones(ctx.HttpContext.User, companyId))
                {
                    return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Sin acceso",
                        detail: "Solo puede gestionar los clientes de API de su propia compañía.");
                }
                return await siguiente(ctx).ConfigureAwait(false);
            })
            .WithTags("IRUC · Integración API");

        grupo.MapGet("", (Guid companyId, HttpContext http, IIntegracionesApi api, CancellationToken ct) =>
            Reenviar(api, http, HttpMethod.Get, $"/api/v1/service/iruc/companies/{companyId:D}/external-integrations", null, ct))
            .WithName("IrucIntegracionesListar");

        grupo.MapPost("", async (Guid companyId, HttpContext http, IIntegracionesApi api, CancellationToken ct) =>
            await Reenviar(api, http, HttpMethod.Post, $"/api/v1/service/iruc/companies/{companyId:D}/external-integrations",
                await LeerCuerpoAsync(http.Request, ct).ConfigureAwait(false), ct).ConfigureAwait(false))
            .WithName("IrucIntegracionesCrear");

        grupo.MapPost("/{id:guid}/rotate-secret", async (Guid companyId, Guid id, HttpContext http, IIntegracionesApi api, CancellationToken ct) =>
            await Reenviar(api, http, HttpMethod.Post, Ruta(companyId, id, "rotate-secret"),
                await LeerCuerpoAsync(http.Request, ct).ConfigureAwait(false), ct).ConfigureAwait(false))
            .WithName("IrucIntegracionesRotarSecreto");

        grupo.MapPost("/{id:guid}/block", async (Guid companyId, Guid id, HttpContext http, IIntegracionesApi api, CancellationToken ct) =>
            await Reenviar(api, http, HttpMethod.Post, Ruta(companyId, id, "block"), null, ct).ConfigureAwait(false))
            .WithName("IrucIntegracionesBloquear");

        grupo.MapPost("/{id:guid}/unblock", async (Guid companyId, Guid id, HttpContext http, IIntegracionesApi api, CancellationToken ct) =>
            await Reenviar(api, http, HttpMethod.Post, Ruta(companyId, id, "unblock"), null, ct).ConfigureAwait(false))
            .WithName("IrucIntegracionesDesbloquear");

        grupo.MapPost("/{id:guid}/deactivate", async (Guid companyId, Guid id, HttpContext http, IIntegracionesApi api, CancellationToken ct) =>
            await Reenviar(api, http, HttpMethod.Post, Ruta(companyId, id, "deactivate"), null, ct).ConfigureAwait(false))
            .WithName("IrucIntegracionesDesactivar");
    }

    /// <summary>Super Admin de FLIT, o admin de IRUC (<c>admin_iruc</c>) cuya compañía del token es la de la ruta.</summary>
    private static bool PuedeGestionarIntegraciones(ClaimsPrincipal usuario, Guid companyId)
    {
        if (companyId == Guid.Empty) return false;
        var alcance = Alcance.De(usuario);
        if (alcance.EsSuperAdmin) return true;
        var esAdminIruc = usuario.FindAll("role_code").Any(c => string.Equals(c.Value, "admin_iruc", StringComparison.Ordinal));
        return esAdminIruc && alcance.TenantId == companyId;
    }

    private static string Ruta(Guid companyId, Guid id, string accion) =>
        $"/api/v1/service/iruc/companies/{companyId:D}/external-integrations/{id:D}/{accion}";

    private static async Task<IResult> Reenviar(
        IIntegracionesApi api, HttpContext http, HttpMethod metodo, string ruta, object? cuerpo, CancellationToken ct)
    {
        if (!Guid.TryParse(PoliticaSuperAdmin.Usuario(http.User), out var actor))
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Usuario sin identificador",
                detail: "No se pudo identificar al Super Admin que realiza la acción.");
        }

        var respuesta = await api.EnviarAsync(metodo, ruta, actor, cuerpo, ct).ConfigureAwait(false);
        http.Response.Headers.CacheControl = "no-store";
        return Results.Content(respuesta.Cuerpo, "application/json", Encoding.UTF8, respuesta.Estado);
    }

    /// <summary>Cuerpo JSON opcional. Sin cuerpo (p. ej. bloquear) devuelve null.</summary>
    private static async Task<JsonElement?> LeerCuerpoAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.ContentLength == 0)
        {
            return null;
        }

        try
        {
            return await request.ReadFromJsonAsync<JsonElement>(ct).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
