using System.Text.Json.Serialization;
using Flit.Admin.Application.Plataforma.OtTariff;
using Flit.Api.Authorization;
using Flit.Admin.Domain.Plataforma.OtTariff;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints;

/// <summary>
/// HU #15293 y #15316 — Super Admin descarga la plantilla de 21 columnas e importa el tarifario OT,
/// en Excel de una o de varias hojas, con preview y confirmación idempotente. Solo <c>SuperAdminPolicy</c>.
/// </summary>
public static class AdminPlataformaOtTariffImportEndpoints
{
    public const string TemplatePath = "/api/v1/admin/plataforma/ot-tariff-template";

    /// <summary>Tope del cuerpo: el archivo más 1 MiB para los separadores del multipart (SP-2).</summary>
    private const long MaxRequestBytes = OtTariffTemplateCatalog.MaxFileBytes + (1024 * 1024);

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

        imports.MapGet("/{importId:guid}", GetImportAsync)
            .WithName("AdminTransitOfficeTariffImportsGet")
            .Produces<OtTariffImportDetail>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        imports.MapPost("/preview", PreviewAsync)
            .WithName("AdminTransitOfficeTariffImportsPreview")
            .DisableAntiforgery()
            .Accepts<IFormFile>("multipart/form-data")
            .Produces<OtTariffImportDetail>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces<PreviewErrorResponse>(StatusCodes.Status422UnprocessableEntity);

        imports.MapPost("/{importId:guid}/confirm", ConfirmAsync)
            .WithName("AdminTransitOfficeTariffImportsConfirm")
            .Produces<OtTariffImportResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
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
        if (!CotizacionActor.TryResolve(httpContext.User, out var actorId))
            return CotizacionActor.Requerido();

        // El tope se fija antes de leer: un cuerpo enorme no llega a la memoria del servicio.
        if (httpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            limit.MaxRequestBodySize = MaxRequestBytes;

        IFormFile? file = null;
        if (httpContext.Request.HasFormContentType)
        {
            try
            {
                var form = await httpContext.Request
                    .ReadFormAsync(new FormOptions { MultipartBodyLengthLimit = MaxRequestBytes }, cancellationToken)
                    .ConfigureAwait(false);
                file = form.Files.GetFile("file") ?? (form.Files.Count > 0 ? form.Files[0] : null);
            }
            catch (Exception ex) when (ex is BadHttpRequestException or InvalidDataException)
            {
                return PreviewError(new PreviewErrorResponse(OtTariffImportErrors.ArchivoInvalido, null));
            }
        }

        await using var stream = file?.OpenReadStream();
        var outcome = await handler
            .HandleAsync(id, year, stream, file?.FileName, actorId, cancellationToken)
            .ConfigureAwait(false);
        return outcome.Issues.Count > 0
            ? PreviewError(new PreviewErrorResponse(outcome.Error!, outcome.Issues))
            : ToResult(outcome.Preview, outcome.Error, outcome.NotFound);
    }

    private static async Task<IResult> ConfirmAsync(
        Guid id,
        int year,
        Guid importId,
        HttpContext httpContext,
        [FromServices] ConfirmOtTariffImportHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CotizacionActor.TryResolve(httpContext.User, out var actorId))
            return CotizacionActor.Requerido();

        var (result, error, notFound) = await handler
            .HandleAsync(id, year, importId, actorId, cancellationToken)
            .ConfigureAwait(false);
        return ToResult(result, error, notFound);
    }

    private static async Task<IResult> GetImportAsync(
        Guid id,
        int year,
        Guid importId,
        [FromServices] GetOtTariffImportHandler handler,
        CancellationToken cancellationToken)
    {
        var (detail, error, notFound) = await handler
            .HandleAsync(id, year, importId, cancellationToken)
            .ConfigureAwait(false);
        return ToResult(detail, error, notFound);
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

    private static IResult ToResult<T>(T? body, string? error, bool notFound)
    {
        if (notFound)
            return Results.NotFound(new ErrorResponse(error!));
        if (error is OtTariffImportErrors.ConflictoConcurrencia
            or OtTariffImportErrors.LoteObsoleto
            or OtTariffImportErrors.ImportacionReemplazada)
            return Results.Json(new ErrorResponse(error), statusCode: StatusCodes.Status409Conflict);
        if (error is not null)
            return Results.Json(new ErrorResponse(error), statusCode: StatusCodes.Status422UnprocessableEntity);
        return Results.Ok(body);
    }

    private static IResult PreviewError(PreviewErrorResponse body) =>
        Results.Json(body, statusCode: StatusCodes.Status422UnprocessableEntity);

    private sealed record ErrorResponse(string Error);

    /// <summary><c>details</c> ubica las celdas rechazadas; nunca repite su contenido (SP-17).</summary>
    private sealed record PreviewErrorResponse(
        string Error,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        IReadOnlyList<OtTariffCellIssue>? Details);
}
