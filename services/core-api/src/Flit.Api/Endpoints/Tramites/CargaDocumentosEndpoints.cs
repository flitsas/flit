using Flit.Api.Authorization;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Flit.Api.Endpoints.Tramites;

/// <summary>
/// Épica #14676 (HU #14993, ADR-0100) — carga masiva de documentos entre trámites. Esta HU publica
/// <c>POST /api/v1/tramites/carga-documentos/faltantes</c>: los faltantes documentales de hasta 100 trámites en una llamada.
/// </summary>
/// <remarks>
/// <list type="bullet">
///   <item>Permiso: <c>tramites.create</c> (el que habilita armar y completar trámites con sus adjuntos); no se crea uno nuevo.</item>
///   <item>El principal (canal <c>tramites</c>, perfil, compañía) lo arma el servidor desde el token y el
///   <c>TenantEnforcementMiddleware</c> (ruta en <c>RuntimeScopedRoutes</c>), NUNCA del cuerpo. Gestor: compañía del JWT.
///   Super Admin: la compañía elegida con <c>X-Tenant-Id</c> (400 <c>compania_requerida</c> si no eligió).</item>
///   <item>Errores en ProblemDetails con el código estable en <c>error</c>: 400 <c>seleccion_vacia</c> / <c>excede_tope_tramites</c> /
///   <c>compania_requerida</c>. Un trámite que no se ve es «no encontrado» dentro de la respuesta 200, idéntico a uno inexistente.</item>
/// </list>
/// Uso de ejemplo:
/// <code>
/// POST /api/v1/tramites/carga-documentos/faltantes
/// { "instanceIds": ["…"], "tramites": [{ "id": "FLT-000123" }, { "placa": "ABC123" }] }
/// → 200 { "items": [ … ], "noDisponibles": [ … ] }
/// </code>
/// </remarks>
internal static class CargaDocumentosEndpoints
{
    public const string RutaFaltantes = "/api/v1/tramites/carga-documentos/faltantes";

    /// <summary>Permiso existente que habilita adjuntar documentos a un trámite (no se crea uno nuevo, ADR-0100).</summary>
    public const string Permiso = "tramites.create";

    public const string SeleccionVacia = "seleccion_vacia";
    public const string ExcedeTope = "excede_tope_tramites";
    public const string CompaniaRequerida = "compania_requerida";

    internal static IEndpointRouteBuilder MapCargaDocumentosEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapPost(RutaFaltantes, FaltantesAsync)
            .RequireAuthorization()
            .RequireModulePermission(Permiso)
            .WithName("PostCargaDocumentosFaltantes")
            .WithSummary("Faltantes documentales de un lote de trámites (solo lectura, hasta 100)")
            .Produces<FaltantesLoteResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return app;
    }

    public sealed record CargaDocumentosSeleccionBody(
        IReadOnlyList<Guid>? InstanceIds,
        IReadOnlyList<CargaDocumentosReferenciaBody>? Tramites);

    public sealed record CargaDocumentosReferenciaBody(string? Id, string? Placa);

    private static async Task<IResult> FaltantesAsync(
        HttpContext http,
        [FromBody] CargaDocumentosSeleccionBody? body,
        ConsultarFaltantesLoteHandler handler,
        CancellationToken ct)
    {
        if (ConsolidadoLoteEndpoints.UsuarioDelToken(http.User) is not { } usuarioId)
            return Results.Unauthorized();

        // El tenant y el perfil salen del middleware, nunca del cuerpo.
        var (tenantId, isSuperAdmin) = RequestTenantResolver.FromItems(http);
        if (isSuperAdmin && (tenantId is null || tenantId == Guid.Empty))
        {
            return ConsolidadoLoteEndpoints.Problema(StatusCodes.Status400BadRequest, CompaniaRequerida,
                "Elige la compañía cuyos trámites quieres consultar.");
        }

        var principal = CargaDocumentosPrincipal.DeUsuario(
            usuarioId, isSuperAdmin ? CargaDocumentosPerfil.SuperAdmin : CargaDocumentosPerfil.Gestor, tenantId);

        try
        {
            var respuesta = await handler.HandleAsync(
                principal,
                body?.InstanceIds,
                body?.Tramites?.Select(t => new CargaDocumentosReferencia(t.Id, t.Placa)).ToList(),
                ct).ConfigureAwait(false);
            return Results.Ok(respuesta);
        }
        catch (SeleccionVaciaException ex)
        {
            return ConsolidadoLoteEndpoints.Problema(StatusCodes.Status400BadRequest, SeleccionVacia, ex.Message);
        }
        catch (ExcedeTopeTramitesException ex)
        {
            return ConsolidadoLoteEndpoints.Problema(StatusCodes.Status400BadRequest, ExcedeTope,
                $"Puedes cargar hasta {ex.Maximo} trámites a la vez. Quita {ex.Pedidos - ex.Maximo} de la selección.");
        }
    }
}
