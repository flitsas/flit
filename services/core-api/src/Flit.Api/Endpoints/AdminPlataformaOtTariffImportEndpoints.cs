using System.Security.Claims;
using Flit.Admin.Application.Plataforma.OtTariff;
using Flit.Api.Authorization;
using Flit.Admin.Domain.Plataforma.OtTariff;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints;

/// <summary>
/// HU #15293 — Super Admin descarga la plantilla de 21 columnas e importa el tarifario OT
/// con preview y confirmación idempotente. Solo <c>SuperAdminPolicy</c>.
/// </summary>
public static class AdminPlataformaOtTariffImportEndpoints
{
    public const string TemplatePath = "/api/v1/admin/plataforma/ot-tariff-template";

    public static IEndpointRouteBuilder MapAdminPlataformaOtTariffImportEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var template = app.MapGroup(TemplatePath)
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithTags("Admin · Plataforma · Cotización");

        template.MapGet("", DownloadTemplate)
            .WithName("AdminPlataformaOtTariffTemplateDownload")
            .Produces(StatusCodes.Status200OK, contentType: OtTariffTemplateCatalog.SpreadsheetMimetype);

        var imports = app.MapGroup("/api/v1/admin/transit-offices/{id:guid}/tariffs/{year:int}/imports")
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithTags("Admin · Plataforma · Cotización");

        imports.MapGet("", ListImportsAsync)
            .WithName("AdminTransitOfficeTariffImportsList")
            .Produces<OtTariffImportListResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        imports.MapPost("/preview", PreviewAsync)
            .WithName("AdminTransitOfficeTariffImportsPreview")
            .DisableAntiforgery()
            .Accepts<IFormFile>("multipart/form-data")
            .Produces<OtTariffImportResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        imports.MapPost("/{importId:guid}/confirm", ConfirmAsync)
            .WithName("AdminTransitOfficeTariffImportsConfirm")
            .Produces<OtTariffImportResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        return app;
    }

    private static IResult DownloadTemplate([FromServices] DownloadOtTariffTemplateHandler handler)
    {
        var file = handler.Handle();
        return Results.File(file.Content, file.Mimetype, file.Filename);
    }

    private static async Task<IResult> PreviewAsync(
        Guid id,
        int year,
        HttpContext httpContext,
        [FromServices] PreviewOtTariffImportHandler handler,
        CancellationToken cancellationToken)
    {
        IFormFile? file = null;
        if (httpContext.Request.HasFormContentType)
        {
            var form = await httpContext.Request.ReadFormAsync(cancellationToken).ConfigureAwait(false);
            file = form.Files.GetFile("file") ?? (form.Files.Count > 0 ? form.Files[0] : null);
        }

        await using var stream = file?.OpenReadStream();
        var (preview, error, notFound) = await handler
            .HandleAsync(id, year, stream, file?.FileName, ResolveUserId(httpContext.User), cancellationToken)
            .ConfigureAwait(false);
        return ToResult(preview, error, notFound);
    }

    private static async Task<IResult> ConfirmAsync(
        Guid id,
        int year,
        Guid importId,
        HttpContext httpContext,
        [FromServices] ConfirmOtTariffImportHandler handler,
        CancellationToken cancellationToken)
    {
        var (result, error, notFound) = await handler
            .HandleAsync(id, year, importId, ResolveUserId(httpContext.User), cancellationToken)
            .ConfigureAwait(false);
        if (error == OtTariffImportErrors.ConflictoConcurrencia)
            return Results.Json(new ErrorResponse(error), statusCode: StatusCodes.Status409Conflict);
        return ToResult(result, error, notFound);
    }

    private static async Task<IResult> ListImportsAsync(
        Guid id,
        int year,
        [FromServices] ListOtTariffImportsHandler handler,
        CancellationToken cancellationToken)
    {
        var (list, error, notFound) = await handler.HandleAsync(id, year, cancellationToken).ConfigureAwait(false);
        if (notFound)
            return Results.NotFound(new ErrorResponse(error!));
        if (error is not null)
            return Results.Json(new ErrorResponse(error), statusCode: StatusCodes.Status422UnprocessableEntity);
        return Results.Ok(list);
    }

    private static IResult ToResult(OtTariffImportResponse? body, string? error, bool notFound)
    {
        if (notFound)
            return Results.NotFound(new ErrorResponse(error!));
        if (error is not null)
            return Results.Json(new ErrorResponse(error), statusCode: StatusCodes.Status422UnprocessableEntity);
        return Results.Ok(body);
    }

    private static Guid? ResolveUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirst("sub")?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(raw, out var id) ? id : null;
    }

    private sealed record ErrorResponse(string Error);
}
