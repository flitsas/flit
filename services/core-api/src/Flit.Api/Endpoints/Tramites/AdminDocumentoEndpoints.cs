using Flit.Api.Authorization;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Flit.Api.Endpoints.Tramites;

/// <summary>
/// Bug #14604 / HU #15250 — cambio de documentos de un trámite en CUALQUIER estado (aprobado, anulado y revocado
/// incluidos). Solo el rol Super Admin (el permiso <c>AdminTramiteCargarDocumento</c> ya no basta); el gate de estado del
/// gestor (<c>AttachmentRules.AllowsUploadInState</c>) no se toca.
/// </summary>
internal static class AdminDocumentoEndpoints
{
    internal static IEndpointRouteBuilder MapAdminTramiteDocumentoEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/admin/tramites").WithTags("Admin · Trámites (gestión avanzada)");

        // GET /api/v1/admin/tramites/{id}/documentos/tipos — tipos de documento habilitados para el tipo de trámite.
        group.MapGet("/{id:guid}/documentos/tipos", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            AdminDocumentoTiposHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, error) = await handler.HandleAsync(id, tenantId.Value, ct);
            // Solo «no existe» es 404; cualquier otro error del checklist conserva su código estable.
            return error switch
            {
                null => Results.Ok(result),
                "not_found" => Problem(404, "Not Found", error, "No se encontró el trámite."),
                _ => Problem(409, "Conflict", error, "No se pudieron consultar los tipos de documento del trámite."),
            };
        })
        .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
        .WithName("AdminTramiteDocumentoTipos")
        .WithSummary("Tipos de documento que el Super Admin puede cargar: matriz del tipo de trámite y adjuntos que ya tiene, sin consolidados")
        .Produces<IReadOnlyList<AdminDocumentoTipoDto>>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);

        // POST /api/v1/admin/tramites/{id}/documentos — multipart: file + tipo + observacion (+ attachmentId) → 201.
        group.MapPost("/{id:guid}/documentos", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            [FromForm] string? tipo,
            [FromForm] string? observacion,
            [FromForm] Guid? attachmentId,
            IFormFile? file,
            HttpContext http,
            AdminCargarDocumentoHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");
            if (file is null || file.Length == 0)
                return Problem(400, "Bad Request", "missing_file", "Falta el archivo (file).");

            await using var stream = file.OpenReadStream();
            var input = new AdminCargarDocumentoInput(
                tipo ?? string.Empty, observacion, file.FileName, file.ContentType, file.Length, stream, attachmentId,
                TrustedClientIp.Resolve(http));

            var (result, error) = await handler.HandleAsync(id, tenantId.Value, input, ResolveUserId(http.User), ct);
            return error switch
            {
                null => Results.Created($"/api/v1/tramites/instances/{id}/attachments/{result!.AttachmentId}", result),
                "missing_file" => Problem(400, "Bad Request", error, "Falta el archivo (file)."),
                "invalid_tipo" => Problem(400, "Bad Request", error, "Indique un tipo de documento válido."),
                "invalid_mime" => Problem(400, "Bad Request", error, "Tipo de archivo no permitido para este documento."),
                "file_too_large" => Problem(400, "Bad Request", error, "El archivo excede el tamaño máximo permitido para este documento."),
                AdminCargarDocumentoHandler.ObservacionRequerida => Problem(400, "Bad Request", error, "La observación es obligatoria."),
                AdminCargarDocumentoHandler.ObservacionDemasiadoLarga => Problem(400, "Bad Request", error,
                    $"La observación no puede superar {AdminCargarDocumentoHandler.MaxObservacion} caracteres."),
                AdminCargarDocumentoHandler.TipoNoHabilitado => Problem(422, "Unprocessable Entity", error,
                    "Ese tipo de documento no está habilitado para el tipo de este trámite."),
                AdminCargarDocumentoHandler.ContenidoInvalido => Problem(400, "Bad Request", error,
                    "El contenido del archivo no corresponde a un PDF o una imagen válidos."),
                "not_found" => Problem(404, "Not Found", error, "No se encontró el trámite."),
                AdminCargarDocumentoHandler.AdjuntoNoEncontrado => Problem(404, "Not Found", error,
                    "El documento que quieres reemplazar ya no está vigente en este trámite."),
                AdminCargarDocumentoHandler.CambioSimultaneo => Problem(409, "Conflict", error,
                    "El documento cambió mientras se guardaba. Actualice la página e intente de nuevo."),
                _ => Problem(409, "Conflict", error, "No se pudo cargar el documento."),
            };
        })
        .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
        .WithName("AdminTramiteCargarDocumento")
        .WithSummary("Carga o reemplaza cualquier documento de un trámite en cualquier estado (Super Admin, motivo obligatorio)")
        .DisableAntiforgery()
        .Produces<AdminCargarDocumentoResult>(StatusCodes.Status201Created)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict)
        .Produces(StatusCodes.Status422UnprocessableEntity);

        MapVersiones(group);

        return app;
    }

    /// <summary>
    /// HU #15252 — versiones anteriores, solo rol Super Admin. No usan la policy de rol porque el criterio es responder
    /// 404 (no 403) a cualquier otro: para ellos el recurso no existe.
    /// </summary>
    private static void MapVersiones(RouteGroupBuilder group)
    {
        // GET /api/v1/admin/tramites/{id}/documentos/versiones
        group.MapGet("/{id:guid}/documentos/versiones", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            HttpContext http,
            AdminDocumentoVersionesHandler handler,
            CancellationToken ct) =>
        {
            if (!CompanyTenantAccess.IsSuperAdmin(http.User) || tenantId is null || tenantId == Guid.Empty)
                return VersionNoEncontrada();

            var (result, error) = await handler.ListarAsync(id, tenantId.Value, ct);
            return error is null ? Results.Ok(result) : VersionNoEncontrada();
        })
        .RequireAuthorization()
        .WithName("AdminTramiteDocumentoVersiones")
        .WithSummary("Versiones anteriores de los documentos del trámite (solo Super Admin; 404 para los demás)")
        .Produces<VersionesAnterioresResponse>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status404NotFound);

        // GET /api/v1/admin/tramites/{id}/documentos/versiones/{versionId}/preview-url
        group.MapGet("/{id:guid}/documentos/versiones/{versionId:guid}/preview-url", async (
            Guid id,
            Guid versionId,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            HttpContext http,
            AdminDocumentoVersionesHandler handler,
            CancellationToken ct) =>
        {
            if (!CompanyTenantAccess.IsSuperAdmin(http.User) || tenantId is null || tenantId == Guid.Empty)
                return VersionNoEncontrada();

            var (result, error) = await handler.PreviewUrlAsync(id, tenantId.Value, versionId, ct);
            return error switch
            {
                null => Results.Ok(new { url = result!.Url, expiresAt = result.ExpiresAt, filename = result.Filename }),
                "storage_unavailable" => Problem(503, "Service Unavailable", error,
                    "No se pudo obtener la URL de previsualización."),
                _ => VersionNoEncontrada(),
            };
        })
        .RequireAuthorization()
        .WithName("AdminTramiteDocumentoVersionPreviewUrl")
        .WithSummary("URL de vista de una versión anterior (solo Super Admin; 404 para los demás)")
        .Produces(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status503ServiceUnavailable);

        // GET /api/v1/admin/tramites/{id}/documentos/versiones/{versionId}/download
        group.MapGet("/{id:guid}/documentos/versiones/{versionId:guid}/download", async (
            Guid id,
            Guid versionId,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            HttpContext http,
            AdminDocumentoVersionesHandler handler,
            CancellationToken ct) =>
        {
            if (!CompanyTenantAccess.IsSuperAdmin(http.User) || tenantId is null || tenantId == Guid.Empty)
                return VersionNoEncontrada();

            var (result, error) = await handler.DescargarAsync(id, tenantId.Value, versionId, ct);
            return error is null
                ? Results.File(result!.Content, result.Mimetype, result.Filename)
                : VersionNoEncontrada();
        })
        .RequireAuthorization()
        .WithName("AdminTramiteDocumentoVersionDownload")
        .WithSummary("Descarga de una versión anterior (solo Super Admin; 404 para los demás)")
        .Produces(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status404NotFound);
    }

    /// <summary>Misma respuesta para «no eres Super Admin» y «no existe».</summary>
    private static IResult VersionNoEncontrada() =>
        Problem(404, "Not Found", "not_found", "No se encontró el documento.");

    /// <summary>ProblemDetails con <c>detail</c> en español y el código estable en <c>error</c>.</summary>
    private static IResult Problem(int status, string title, string? codigo, string detail) =>
        Results.Problem(
            statusCode: status,
            title: codigo ?? title, // el front lee el código de negocio en `title` (convención de revocatoria) y `detail` como respaldo
            detail: detail,
            extensions: new Dictionary<string, object?> { ["error"] = codigo });

    /// <summary>Usuario autenticado (claim <c>sub</c>), para la trazabilidad en <c>ProcedureInstanceEvent</c>.</summary>
    private static Guid? ResolveUserId(System.Security.Claims.ClaimsPrincipal user)
    {
        var raw = user.FindFirst("sub")?.Value
            ?? user.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(raw, out var id) ? id : null;
    }
}
