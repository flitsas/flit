using Flit.Infrastructure.Documents.Tracking;
using System.Security.Claims;
using Flit.Admin.Application.Plataforma.Mandatos;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Application.Auditing;
using Flit.Api.Authorization;
using Flit.Api.Endpoints.Auditing;
using Flit.Infrastructure.Documents;
using Flit.Tramites.Application.Documents;
using Flit.Tramites.Domain.Documents;
using Flit.Tramites.Domain.Integration;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints;

/// <summary>
/// SuperAdmin — Plataforma → Mandatos: preview, CRUD de config por OT, plantilla propia y OCR.
/// </summary>
public static class AdminPlataformaMandatosEndpoints
{
    public static IEndpointRouteBuilder MapAdminPlataformaMandatosEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app
            .MapGroup("/api/v1/admin/plataforma/mandatos")
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithTags("Admin · Plataforma · Mandatos");

        group.MapGet("", ListAsync)
            .WithName("AdminPlataformaMandatosList")
            .Produces(StatusCodes.Status200OK);

        group.MapGet("/ot/{officeId:guid}", GetAsync)
            .WithName("AdminPlataformaMandatosGet")
            .Produces<MandateOtConfigView>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        group.MapPut("/ot/{officeId:guid}", UpsertAsync)
            .WithName("AdminPlataformaMandatosUpsert")
            .Produces<MandateOtConfigView>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        group.MapPatch("/ot/{officeId:guid}/default-signer", SetDefaultSignerAsync)
            .WithName("AdminPlataformaMandatosSetDefaultSigner")
            .Produces<MandateOtConfigView>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        group.MapDelete("/ot/{officeId:guid}", DeleteAsync)
            .WithName("AdminPlataformaMandatosDelete")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status404NotFound);

        group.MapPost("/ot/{officeId:guid}/template", UploadTemplateAsync)
            .WithName("AdminPlataformaMandatosUploadTemplate")
            .DisableAntiforgery()
            .Produces<MandateOtConfigView>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);

        group.MapPut("/ot/{officeId:guid}/template/editor", SaveEditorAsync)
            .WithName("AdminPlataformaMandatosSaveEditor")
            .Produces<MandateOtConfigView>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        group.MapDelete("/ot/{officeId:guid}/template", DeleteTemplateAsync)
            .WithName("AdminPlataformaMandatosDeleteTemplate")
            .Produces<MandateOtConfigView>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        // HU #13168 — catálogo único de formatos (solo lectura: sin POST ni DELETE, el equipo FLIT gestiona la lista).
        group.MapGet("/formatos", ListFormatsAsync)
            .WithName("AdminPlataformaMandatosFormats")
            .Produces(StatusCodes.Status200OK);

        // HU #13171 — el Super Admin edita nombre, tipo y plantilla de un formato EXISTENTE (sin POST ni DELETE: 405;
        // un código nuevo: 404). RowVersion obligatorio; bitácora en admin.tenant_config_audit_logs.
        group.MapGet("/formatos/{code}", GetFormatAsync)
            .WithName("AdminPlataformaMandatosFormatGet")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        // Feature B (Oleada 2) — PDF del historial de versiones: MISMO grupo (SuperAdminPolicy) y MISMO servicio que GET formatos/{code}
        // (sus «versions»). Sin el texto de la plantilla ni la huella; el autor por su nombre.
        group.MapGet("/formatos/{code}/versions/pdf", GetFormatVersionsPdfAsync)
            .WithName("AdminPlataformaMandatosFormatVersionsPdf")
            .Produces(StatusCodes.Status200OK, contentType: "application/pdf")
            .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/formatos/{code}/versions/{versionNumber:int}", GetFormatVersionAsync)
            .WithName("AdminPlataformaMandatosFormatVersion")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        group.MapPut("/formatos/{code}", UpdateFormatAsync)
            .WithName("AdminPlataformaMandatosFormatUpdate")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        // «Restablecer redacción de fábrica»: el formato vuelve al texto original del sistema (versión vigente 0). Conserva
        // el nombre, el tipo y las versiones publicadas. RowVersion obligatorio; misma bitácora que la edición.
        group.MapPost("/formatos/{code}/restablecer-plantilla", ResetFormatTemplateAsync)
            .WithName("AdminPlataformaMandatosFormatResetTemplate")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        // HU #13173 — vista previa de la plantilla EN BORRADOR de un formato: valida y genera el PDF de muestra sin guardar nada.
        group.MapPost("/formatos/{code}/preview", PreviewDraftAsync)
            .WithName("AdminPlataformaMandatosFormatDraftPreview")
            .Produces(StatusCodes.Status200OK, contentType: "application/pdf")
            .Produces(StatusCodes.Status400BadRequest);

        group.MapGet("/{templateCode}/preview", PreviewTemplateAsync)
            .WithName("AdminPlataformaMandatosPreview")
            .Produces(StatusCodes.Status200OK, contentType: "application/pdf")
            .Produces(StatusCodes.Status400BadRequest);

        group.MapGet("/ot/{officeId:guid}/preview", PreviewOtAsync)
            .WithName("AdminPlataformaMandatosPreviewOt")
            .Produces(StatusCodes.Status200OK, contentType: "application/pdf")
            .Produces(StatusCodes.Status404NotFound);

        // Simulador (HU #11706): arma el escenario y genera / envía el PDF SIN tocar ningún trámite.
        group.MapGet("/simulador/ot/{officeId:guid}/mandatarios", ListSimulatorSignersAsync)
            .WithName("AdminPlataformaMandatosSimuladorSigners")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        group.MapPost("/simulador/preview", SimulatePreviewAsync)
            .WithName("AdminPlataformaMandatosSimuladorPreview")
            .Produces(StatusCodes.Status200OK, contentType: "application/pdf")
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);

        group.MapPost("/simulador/enviar", SimulateSendAsync)
            .WithName("AdminPlataformaMandatosSimuladorEnviar")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status502BadGateway);

        group.MapGet("/ot/{officeId:guid}/company-rules", ListCompanyRulesAsync)
            .WithName("AdminPlataformaMandatosListCompanyRules")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        group.MapPut("/ot/{officeId:guid}/company-rules/{companyTenantId:guid}", UpsertCompanyRuleAsync)
            .WithName("AdminPlataformaMandatosUpsertCompanyRule")
            .Produces<CompanyOtMandateRuleView>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        group.MapPatch("/ot/{officeId:guid}/company-rules/{companyTenantId:guid}/default-signer", SetCompanyDefaultSignerAsync)
            .WithName("AdminPlataformaMandatosSetCompanyDefaultSigner")
            .Produces<CompanyOtMandateRuleView>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        group.MapDelete("/ot/{officeId:guid}/company-rules/{companyTenantId:guid}", DeleteCompanyRuleAsync)
            .WithName("AdminPlataformaMandatosDeleteCompanyRule")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        return app;
    }

    private static async Task<IResult> ListAsync(
        [FromServices] IMandateConfigAdminService service,
        CancellationToken ct)
    {
        var items = await service.ListAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> ListFormatsAsync(
        [FromServices] IMandateFormatAdminService formats,
        CancellationToken ct)
    {
        var items = await formats.ListAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { items = items.Select(MandatoFormatResponses.Describe).ToList() });
    }

    private static async Task<IResult> GetFormatAsync(
        [FromRoute] string code,
        [FromServices] IMandateFormatAdminService formats,
        CancellationToken ct)
    {
        var detail = await formats.GetAsync(code, ct).ConfigureAwait(false);
        if (detail is null)
            return Results.NotFound();

        return Results.Ok(new
        {
            format = MandatoFormatResponses.Describe(detail.Format),
            body = detail.CurrentBody,
            versions = detail.Versions.Select(v => new
            {
                versionNumber = v.VersionNumber,
                sha256 = v.BodySha256,
                createdAt = v.CreatedAt,
                createdBy = v.CreatedBy,
            }),
        });
    }

    private static Task<IResult> GetFormatVersionsPdfAsync(
        [FromRoute] string code,
        [FromServices] IMandateFormatAdminService formats,
        [FromServices] Flit.Tramites.Domain.Repositories.IProcedureInstanceRepository nombres,
        [FromServices] ITrackingDocumentoPdfGenerator generator,
        [FromServices] ILoggerFactory loggerFactory,
        CancellationToken ct) =>
        TrackingDocumentoPdfEndpoints.LeerYArmarAsync(generator, async () =>
        {
            var detail = await formats.GetAsync(code, ct).ConfigureAwait(false);
            if (detail is null)
                return (null, TrackingDocumentoPdfEndpoints.Fuera(TrackingDocumentoPdfEndpoints.Mensajes.FormatoFuera, StatusCodes.Status404NotFound));
            if (detail.Versions.Count > TrackingDocumentoPdfEndpoints.TopeFilas)
                return (null, TrackingDocumentoPdfEndpoints.Fallo(TrackingDocumentoPdfEndpoints.Mensajes.FormatoFallo));
            var autores = await TrackingDocumentoPdfEndpoints.NombresAsync(nombres, detail.Versions.Select(v => v.CreatedBy), ct).ConfigureAwait(false);
            return (HistorialesPdfMapper.FormatoMandato(detail, autores), null);
        }, HistorialesPdfMapper.NombreArchivoFormato(code), TrackingDocumentoPdfEndpoints.Mensajes.FormatoFallo,
            "versiones del formato de mandato", loggerFactory.CreateLogger("TrackingDocumentoPdf"), ct);

    private static async Task<IResult> GetFormatVersionAsync(
        [FromRoute] string code,
        [FromRoute] int versionNumber,
        [FromServices] IMandateFormatAdminService formats,
        CancellationToken ct)
    {
        var found = await formats.GetVersionAsync(code, versionNumber, ct).ConfigureAwait(false);
        if (found is not { } v)
            return Results.NotFound();

        return Results.Ok(new
        {
            versionNumber = v.Info.VersionNumber,
            sha256 = v.Info.BodySha256,
            createdAt = v.Info.CreatedAt,
            createdBy = v.Info.CreatedBy,
            body = v.Body,
        });
    }

    private static async Task<IResult> UpdateFormatAsync(
        [FromRoute] string code,
        [FromBody] UpdateMandateFormatRequest request,
        HttpContext http,
        ClaimsPrincipal user,
        [FromServices] IMandateFormatAdminService formats,
        CancellationToken ct)
    {
        var result = await formats.UpdateAsync(code, request, MandateEndpointHelpers.ResolveUserId(user), ct).ConfigureAwait(false);

        // HU #13171 — bitácora de éxito, sin cambio real y fallo (con su código); sin cuerpo de plantilla.
        await MandateFormatAudit.WriteAsync(http, code?.Trim().ToLowerInvariant() ?? string.Empty, request, result)
            .ConfigureAwait(false);

        return result.Status switch
        {
            MandateFormatUpdateStatus.Ok => Results.Ok(new
            {
                format = MandatoFormatResponses.Describe(result.Current!),
                changed = result.Changed,
                publishedVersion = result.PublishedVersion,
            }),
            MandateFormatUpdateStatus.NotFound => Results.NotFound(),
            MandateFormatUpdateStatus.Conflict => Results.Conflict(new { error = "row_version_conflict" }),
            _ => Results.Json(
                new { error = result.ErrorCode, unknownVariables = result.UnknownVariables },
                statusCode: StatusCodes.Status400BadRequest),
        };
    }

    /// <summary>Cuerpo de <c>POST /formatos/{code}/restablecer-plantilla</c>.</summary>
    public sealed record ResetMandateFormatTemplateRequest(long? RowVersion);

    private static async Task<IResult> ResetFormatTemplateAsync(
        string code,
        [FromBody] ResetMandateFormatTemplateRequest request,
        HttpContext http,
        ClaimsPrincipal user,
        [FromServices] IMandateFormatAdminService formats,
        CancellationToken ct)
    {
        var result = await formats
            .ResetTemplateAsync(code, request?.RowVersion, MandateEndpointHelpers.ResolveUserId(user), ct)
            .ConfigureAwait(false);

        // Misma bitácora que la edición: la versión anterior y la nueva (0 = redacción de fábrica), sin cuerpo.
        await MandateFormatAudit.WriteAsync(
                http,
                code?.Trim().ToLowerInvariant() ?? string.Empty,
                new UpdateMandateFormatRequest(request?.RowVersion, null, null, null),
                result)
            .ConfigureAwait(false);

        return result.Status switch
        {
            MandateFormatUpdateStatus.Ok => Results.Ok(new
            {
                format = MandatoFormatResponses.Describe(result.Current!),
                changed = result.Changed,
            }),
            MandateFormatUpdateStatus.NotFound => Results.NotFound(),
            MandateFormatUpdateStatus.Conflict => Results.Conflict(new { error = "row_version_conflict" }),
            _ => Results.Json(new { error = result.ErrorCode }, statusCode: StatusCodes.Status400BadRequest),
        };
    }

    private static async Task<IResult> GetAsync(
        Guid officeId,
        [FromServices] IMandateConfigAdminService service,
        CancellationToken ct)
    {
        var view = await service.GetAsync(officeId, ct).ConfigureAwait(false);
        return view is null ? Results.NotFound() : Results.Ok(view);
    }

    private static async Task<IResult> UpsertAsync(
        Guid officeId,
        [FromBody] UpsertMandateOtConfigRequest request,
        ClaimsPrincipal user,
        [FromServices] IMandateConfigAdminService service,
        CancellationToken ct)
    {
        var (status, view) = await service
            .UpsertAsync(officeId, request, MandateEndpointHelpers.ResolveUserId(user), ct)
            .ConfigureAwait(false);

        return MandateEndpointHelpers.MapWrite(status, view);
    }

    private static async Task<IResult> SetDefaultSignerAsync(
        Guid officeId,
        [FromBody] SetOtDefaultSignerRequest request,
        ClaimsPrincipal user,
        [FromServices] IMandateConfigAdminService service,
        CancellationToken ct)
    {
        var (status, view) = await service
            .SetOtDefaultSignerAsync(officeId, request, MandateEndpointHelpers.ResolveUserId(user), ct)
            .ConfigureAwait(false);

        return MandateEndpointHelpers.MapWrite(status, view);
    }

    private static async Task<IResult> DeleteAsync(
        Guid officeId,
        [FromServices] IMandateConfigAdminService service,
        CancellationToken ct)
    {
        var status = await service.DeleteAsync(officeId, ct).ConfigureAwait(false);
        return status == MandateConfigWriteStatus.Ok
            ? Results.NoContent()
            : Results.NotFound();
    }

    private static async Task<IResult> UploadTemplateAsync(
        Guid officeId,
        HttpRequest http,
        ClaimsPrincipal user,
        [FromServices] IMandateConfigAdminService service,
        CancellationToken ct)
    {
        if (!http.HasFormContentType)
            return Results.BadRequest(new { error = "multipart_requerido" });

        var form = await http.ReadFormAsync(ct).ConfigureAwait(false);
        var file = form.Files.GetFile("file") ?? (form.Files.Count > 0 ? form.Files[0] : null);
        if (file is null || file.Length == 0)
            return Results.BadRequest(new { error = "archivo_requerido" });

        await using var stream = file.OpenReadStream();
        var (status, view) = await service
            .UploadPdfTemplateAsync(officeId, stream, file.FileName, MandateEndpointHelpers.ResolveUserId(user), ct)
            .ConfigureAwait(false);

        return MandateEndpointHelpers.MapWrite(status, view);
    }

    private static async Task<IResult> SaveEditorAsync(
        Guid officeId,
        [FromBody] SaveMandateEditorBodyRequest request,
        ClaimsPrincipal user,
        [FromServices] IMandateConfigAdminService service,
        CancellationToken ct)
    {
        var (status, view) = await service
            .SaveEditorBodyAsync(officeId, request, MandateEndpointHelpers.ResolveUserId(user), ct)
            .ConfigureAwait(false);

        return MandateEndpointHelpers.MapWrite(status, view);
    }

    private static async Task<IResult> DeleteTemplateAsync(
        Guid officeId,
        ClaimsPrincipal user,
        [FromServices] IMandateConfigAdminService service,
        CancellationToken ct)
    {
        var (status, view) = await service
            .DeleteCustomTemplateAsync(officeId, MandateEndpointHelpers.ResolveUserId(user), ct)
            .ConfigureAwait(false);

        return MandateEndpointHelpers.MapWrite(status, view);
    }

    private static async Task<IResult> PreviewTemplateAsync(
        [FromRoute] string templateCode,
        [FromQuery] Guid? officeId,
        [FromServices] IMandatoGenerator generator,
        [FromServices] IMandateConfigAdminService service,
        [FromServices] IMandateFormatTemplateProvider formatTemplates,
        CancellationToken ct)
    {
        var code = templateCode?.Trim() ?? string.Empty;

        // HU #13173 — auto no es una redacción, pero con un organismo SÍ tiene vista previa: la redacción efectiva
        // de ese organismo (la misma de su vista previa propia). Sin organismo no hay nada que resolver.
        if (string.Equals(code, MandatoTemplateResolver.Auto, StringComparison.OrdinalIgnoreCase))
        {
            if (officeId is null)
            {
                return Results.Json(
                    new
                    {
                        error = "organismo_requerido",
                        message = "La redacción automática depende del organismo: envía officeId o usa la vista previa del organismo (GET /mandatos/ot/{officeId}/preview).",
                    },
                    statusCode: StatusCodes.Status400BadRequest);
            }

            return await PreviewOtAsync(officeId.Value, service, generator, formatTemplates, ct).ConfigureAwait(false);
        }

        if (!MandatoFormatCatalog.IsRedaction(code))
            return MandatoFormatResponses.InvalidPreviewCode();

        var doc = generator.GenerateMandato(MandatoPreviewSample.Build(code));
        return Results.File(doc.Content, contentType: "application/pdf");
    }

    /// <summary>Cuerpo de <c>POST /formatos/{code}/preview</c>: la plantilla en borrador.</summary>
    public sealed record FormatDraftPreviewRequest(string? Body);

    private static IResult PreviewDraftAsync(
        [FromRoute] string code,
        [FromBody] FormatDraftPreviewRequest request,
        [FromServices] IMandatoGenerator generator)
    {
        var formatCode = code?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!MandatoFormatCatalog.IsRedaction(formatCode))
            return MandatoFormatResponses.InvalidPreviewCode();

        var body = request?.Body?.Trim() ?? string.Empty;
        if (body.Length > MandatoFormatResponses.MaxTemplateBodyLength)
        {
            return Results.Json(
                new { error = "plantilla_demasiado_larga", maxLength = MandatoFormatResponses.MaxTemplateBodyLength },
                statusCode: StatusCodes.Status400BadRequest);
        }

        var validation = MandatoTemplateValidator.Validate(body);
        if (!validation.IsValid)
            return MandatoFormatResponses.InvalidTemplateBody(validation);

        // Muestra ficticia (MandatoPreviewSample): ninguna persona real, y nada se persiste.
        var sample = MandatoPreviewSample.Build(formatCode, datosDeMuestra: true) with
        {
            CustomTemplateKind = MandatoCustomTemplateKindCodes.Editor,
            CustomTemplateBody = body,
        };
        var doc = generator.GenerateMandato(sample);
        return Results.File(doc.Content, contentType: "application/pdf");
    }

    private static async Task<IResult> PreviewOtAsync(
        Guid officeId,
        [FromServices] IMandateConfigAdminService service,
        [FromServices] IMandatoGenerator generator,
        [FromServices] IMandateFormatTemplateProvider formatTemplates,
        CancellationToken ct)
    {
        var view = await service.GetAsync(officeId, ct).ConfigureAwait(false);
        if (view is null) return Results.NotFound();

        byte[]? customPdf = null;
        if (view.CustomTemplateKind == MandatoCustomTemplateKindCodes.Pdf)
            customPdf = await service.OpenCustomPdfAsync(officeId, ct).ConfigureAwait(false);

        // HU #13172 — la vista previa del organismo muestra lo que recibirá un trámite nuevo: la plantilla vigente del formato.
        var applied = await MandatoFormatTemplateApplier
            .ApplyAsync(BuildOtPreviewData(view, customPdf), formatTemplates, null, ct)
            .ConfigureAwait(false);
        var doc = generator.GenerateMandato(applied.Data);
        return Results.File(doc.Content, contentType: "application/pdf");
    }

    /// <summary>
    /// Arma la muestra de la vista previa de UN organismo. Está separado del endpoint para poder
    /// comprobar por pruebas que el organismo viaja (HU #11719): el defecto que corrige no se ve en
    /// el PDF renderizado, solo en qué datos se le pasan al generador.
    /// </summary>
    public static MandatoData BuildOtPreviewData(MandateOtConfigView view, byte[]? customPdf)
    {
        ArgumentNullException.ThrowIfNull(view);

        // HU #11719 — el organismo va explícito. Sin él, la muestra se arma con el OT CANÓNICO de la
        // plantilla (municipio ⇒ Envigado, genérico ⇒ Medellín), así que la vista previa de Bogotá
        // decía «SECRETARIA DE MOVILIDAD DE MEDELLIN … en la ciudad de Medellín». Es la única vista
        // que el administrador tiene por OT desde la HU #11705, y le mostraba otro municipio.
        // La ciudad va como marcador, igual que en el simulador: catalogs.transit_offices solo guarda
        // el código DIVIPOLA y el generador lo descarta a propósito (HU #11016).
        var sample = MandatoPreviewSample.Build(
            view.TemplateCode,
            organismo: new OrganismoTransito(view.Code, view.Name, MandatoPreviewSample.PhCiudadOrganismo));

        return sample with
        {
            InstitutionalMandataryName = view.InstitutionalMandataryName ?? sample.InstitutionalMandataryName,
            InstitutionalMandataryNit = view.InstitutionalMandataryNit ?? sample.InstitutionalMandataryNit,
            Familia = MandatoFamiliaCodes.Resolve(view.MandataryFamily),
            ChamberCity = view.ChamberCity ?? sample.ChamberCity,
            MandatarySigla = view.MandatarySigla ?? sample.MandatarySigla,
            // Abierto: bloque con líneas (Manual) y sin firmante en el sample.
            // Institucional: SinBloque (solo mandante).
            Mandatario = MandatoAssignmentModeCodes.IsOpen(view.AssignmentMode)
                ? null
                : sample.Mandatario,
            ModoFirmaMandatario = MandatoAssignmentModeCodes.IsInstitutional(view.AssignmentMode)
                ? MandatarioFirmaModo.SinBloque
                : MandatoAssignmentModeCodes.IsOpen(view.AssignmentMode)
                    ? MandatarioFirmaModo.Manual
                    : sample.ModoFirmaMandatario,
            CustomTemplateKind = view.CustomTemplateKind,
            CustomTemplateBody = view.CustomTemplateBody,
            CustomTemplatePdf = customPdf,
        };
    }

    private static async Task<IResult> ListSimulatorSignersAsync(
        Guid officeId,
        [FromServices] IMandateSimulatorService simulator,
        [FromServices] IMandateConfigAdminService service,
        CancellationToken ct)
    {
        if (await service.GetAsync(officeId, ct).ConfigureAwait(false) is null)
            return Results.NotFound();

        var items = await simulator.ListSignersAsync(officeId, ct).ConfigureAwait(false);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> SimulatePreviewAsync(
        [FromBody] MandateSimulationRequest request,
        [FromServices] IMandateSimulatorService simulator,
        CancellationToken ct)
    {
        var result = await simulator.PreviewAsync(request, ct).ConfigureAwait(false);
        return result.Success
            ? Results.File(result.Content!, contentType: "application/pdf")
            : MapSimulation(result);
    }

    private static async Task<IResult> SimulateSendAsync(
        [FromBody] MandateSimulationSendRequest request,
        [FromServices] IMandateSimulatorService simulator,
        CancellationToken ct)
    {
        var result = await simulator.SendAsync(request, ct).ConfigureAwait(false);
        return result.Success
            ? Results.Ok(new { message = result.Message })
            : MapSimulation(result);
    }

    /// <summary>
    /// Un fallo del proveedor de correo NO es culpa de quien pidió el envío: sale como 502, no como
    /// 400. El mensaje ya viene en lenguaje de negocio desde el servicio.
    /// </summary>
    private static IResult MapSimulation(MandateSimulationResult result) => result.Outcome switch
    {
        MandateSimulationOutcome.OfficeNotFound => Results.NotFound(new { error = "ot_no_encontrado", message = result.Message }),
        MandateSimulationOutcome.SignerNotFound => Results.NotFound(new { error = "mandatario_no_encontrado", message = result.Message }),
        MandateSimulationOutcome.InvalidAssignmentMode => Results.BadRequest(new { error = "assignment_mode_invalido", message = result.Message }),
        MandateSimulationOutcome.InvalidRecipient => Results.BadRequest(new { error = "destinatario_invalido", message = result.Message }),
        MandateSimulationOutcome.SendFailed => Results.Json(
            new { error = "envio_fallido", message = result.Message },
            statusCode: StatusCodes.Status502BadGateway),
        _ => Results.BadRequest(new { error = "simulacion_invalida", message = result.Message }),
    };

    private static async Task<IResult> ListCompanyRulesAsync(
        Guid officeId,
        [FromServices] IMandateConfigAdminService service,
        CancellationToken ct)
    {
        if (await service.GetAsync(officeId, ct).ConfigureAwait(false) is null)
            return Results.NotFound();

        // Bug #12912 — Plataforma › Mandatos es solo SuperAdmin: configura toda la red.
        var items = await service
            .ListCompanyRulesAsync(officeId, OtCompanyVisibility.WholeNetwork, ct)
            .ConfigureAwait(false);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> UpsertCompanyRuleAsync(
        Guid officeId,
        Guid companyTenantId,
        [FromBody] UpsertCompanyOtMandateRuleRequest request,
        HttpContext http,
        ClaimsPrincipal user,
        [FromServices] IMandateConfigAdminService service,
        CancellationToken ct)
    {
        var change = new MandateRuleTypeChange();
        var (status, view) = await service
            .UpsertCompanyRuleAsync(officeId, companyTenantId, request, MandateEndpointHelpers.ResolveUserId(user), change, ct)
            .ConfigureAwait(false);

        // HU #13149 — bitácora del cambio de tipo (éxito con cambio real) o del intento fallido (con su código).
        if (status == MandateConfigWriteStatus.Ok)
        {
            await MandateRuleTypeAudit
                .WriteSuccessAsync(http, AuditVocabulary.Operations.Update, officeId, companyTenantId, change)
                .ConfigureAwait(false);
        }
        else
        {
            await MandateRuleTypeAudit
                .WriteFailureAsync(
                    http, AuditVocabulary.Operations.Update, officeId, companyTenantId,
                    CompanyRuleErrorCode(status), request.AssignmentMode)
                .ConfigureAwait(false);
        }

        return status switch
        {
            MandateConfigWriteStatus.Ok => Results.Ok(view),
            MandateConfigWriteStatus.OfficeNotFound or MandateConfigWriteStatus.CompanyNotFound =>
                Results.NotFound(),
            MandateConfigWriteStatus.InvalidAssignmentMode =>
                Results.BadRequest(new { error = "assignment_mode_invalido" }),
            MandateConfigWriteStatus.InvalidFamily =>
                Results.BadRequest(new { error = "mandatary_family_invalida" }),
            MandateConfigWriteStatus.InstitutionalRequired =>
                Results.BadRequest(new { error = "mandatario_institucional_requerido" }),
            MandateConfigWriteStatus.InvalidDefaultSigner =>
                Results.BadRequest(new { error = "mandatario_default_invalido" }),
            // HU #13148 — otra persona cambió la regla (o falta la versión de una regla existente).
            MandateConfigWriteStatus.Conflict =>
                Results.Conflict(new { error = "row_version_conflict" }),
            _ => Results.BadRequest(),
        };
    }

    /// <summary>Código de error estable de la bitácora (el mismo que el cuerpo de la respuesta, sin datos sensibles).</summary>
    private static string CompanyRuleErrorCode(MandateConfigWriteStatus status) => status switch
    {
        MandateConfigWriteStatus.OfficeNotFound or MandateConfigWriteStatus.CompanyNotFound => "not_found",
        MandateConfigWriteStatus.InvalidAssignmentMode => "assignment_mode_invalido",
        MandateConfigWriteStatus.InvalidFamily => "mandatary_family_invalida",
        MandateConfigWriteStatus.InstitutionalRequired => "mandatario_institucional_requerido",
        MandateConfigWriteStatus.InvalidDefaultSigner => "mandatario_default_invalido",
        MandateConfigWriteStatus.Conflict => "row_version_conflict",
        _ => "bad_request",
    };

    private static async Task<IResult> SetCompanyDefaultSignerAsync(
        Guid officeId,
        Guid companyTenantId,
        [FromBody] SetCompanyDefaultSignerRequest request,
        ClaimsPrincipal user,
        [FromServices] IMandateConfigAdminService service,
        CancellationToken ct)
    {
        var (status, view) = await service
            .SetCompanyDefaultSignerAsync(
                officeId, companyTenantId, request, MandateEndpointHelpers.ResolveUserId(user), OtCompanyVisibility.WholeNetwork, ct)
            .ConfigureAwait(false);

        return status switch
        {
            MandateConfigWriteStatus.Ok => Results.Ok(view),
            MandateConfigWriteStatus.OfficeNotFound or MandateConfigWriteStatus.CompanyNotFound =>
                Results.NotFound(),
            MandateConfigWriteStatus.InvalidDefaultSigner =>
                Results.BadRequest(new { error = "mandatario_default_invalido" }),
            MandateConfigWriteStatus.Conflict =>
                Results.Conflict(new { error = "row_version_conflict" }),
            _ => Results.BadRequest(),
        };
    }

    private static async Task<IResult> DeleteCompanyRuleAsync(
        Guid officeId,
        Guid companyTenantId,
        [FromQuery] long? rowVersion,
        HttpContext http,
        [FromServices] IMandateConfigAdminService service,
        CancellationToken ct)
    {
        var change = new MandateRuleTypeChange();
        var status = await service.DeleteCompanyRuleAsync(
            officeId, companyTenantId, OtCompanyVisibility.WholeNetwork, rowVersion, change, ct).ConfigureAwait(false);

        // HU #13149 — restablecer al default queda en la bitácora con el tipo anterior.
        if (status == MandateConfigWriteStatus.Ok)
        {
            await MandateRuleTypeAudit
                .WriteSuccessAsync(http, AuditVocabulary.Operations.Delete, officeId, companyTenantId, change)
                .ConfigureAwait(false);
        }
        else
        {
            await MandateRuleTypeAudit
                .WriteFailureAsync(
                    http, AuditVocabulary.Operations.Delete, officeId, companyTenantId,
                    CompanyRuleErrorCode(status), attemptedMode: null)
                .ConfigureAwait(false);
        }

        return status switch
        {
            MandateConfigWriteStatus.Ok => Results.NoContent(),
            MandateConfigWriteStatus.Conflict => Results.Conflict(new { error = "row_version_conflict" }),
            _ => Results.NotFound(),
        };
    }
}
