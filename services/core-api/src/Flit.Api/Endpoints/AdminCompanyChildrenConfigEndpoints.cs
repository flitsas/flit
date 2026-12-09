using System.Security.Claims;
using Flit.Admin.Application.Companies.Settings.GetTenantSettings;
using Flit.Admin.Application.Companies.Settings.UpdateTenantSettings;
using Flit.Admin.Application.Companies.TransitOffices.GetTenantAuditLog;
using Flit.Admin.Application.Companies.Whitelist.AddWhitelistEmails;
using Flit.Admin.Application.Companies.Whitelist.GetWhitelist;
using Flit.Admin.Domain.Companies;
using Flit.Api.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints;

/// <summary>
/// HU #12353 — configuración de clientes hijos ejercida por la cabeza de grupo.
/// Reutiliza handlers existentes pasando <c>childTenantId</c> como objetivo.
/// No incluye transit-grants (Feature #12256).
/// </summary>
public static class AdminCompanyChildrenConfigEndpoints
{
    public static IEndpointRouteBuilder MapAdminCompanyChildrenConfigEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app
            .MapGroup("/api/v1/admin/companies/{headTenantId:guid}/children/{childTenantId:guid}")
            .RequireAuthorization(AdminAuthorization.GroupHeadCompanyPolicy)
            .WithTags("Admin · Configuración de hijos");

        group.MapGet("/settings", GetSettingsAsync)
            // HU #12710 — sección reservada al SuperAdmin: la cabeza gestiona de sus hijas solo
            // Representantes y Mandatarios (Epic #12685).
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithName("AdminCompanyChildGetSettings");

        group.MapPut("/settings", UpdateSettingsAsync)
            // HU #12710 — sección reservada al SuperAdmin: la cabeza gestiona de sus hijas solo
            // Representantes y Mandatarios (Epic #12685).
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithName("AdminCompanyChildUpdateSettings");

        group.MapPost("/whitelist", AddWhitelistAsync)
            // HU #12710 — sección reservada al SuperAdmin: la cabeza gestiona de sus hijas solo
            // Representantes y Mandatarios (Epic #12685).
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithName("AdminCompanyChildAddWhitelist");

        group.MapGet("/whitelist", GetWhitelistAsync)
            // HU #12710 — sección reservada al SuperAdmin: la cabeza gestiona de sus hijas solo
            // Representantes y Mandatarios (Epic #12685).
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithName("AdminCompanyChildGetWhitelist");

        group.MapGet("/audit-log", GetAuditLogAsync)
            // HU #12710 — sección reservada al SuperAdmin: la cabeza gestiona de sus hijas solo
            // Representantes y Mandatarios (Epic #12685).
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithName("AdminCompanyChildGetAuditLog");

        // Feature B (Oleada 2) — PDF del historial de la hija: MISMO grupo, MISMA política y MISMA guarda cabeza/hija que /audit-log.
        group.MapGet("/audit-log/pdf", GetAuditLogPdfAsync)
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithName("AdminCompanyChildGetAuditLogPdf")
            // Igual que su ruta hermana AdminCompanyGetAuditLogPdf (solo OpenAPI).
            .Produces(StatusCodes.Status200OK, contentType: "application/pdf")
            .Produces(StatusCodes.Status422UnprocessableEntity)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status500InternalServerError);

        // Mandatarios, representantes, baúl y documentos personalizados — misma consola, tenant = hijo.
        group.MapGroup("/mandate-signers")
            // HU #13195/#13136 — el índice «un activo por origen» responde 409, no 500.
            // HU #13179 — 403 compania_asociada_fuera_de_alcance y 409 mandatario_activo_existente también aquí.
            .AddEndpointFilter<MandateSignerLinkConflictFilter>()
            .MapAdminCompanyMandateSignersChildRoutes();

        group.MapGroup("/legal-representatives")
            .MapAdminCompanyLegalRepresentativesChildRoutes();

        group.MapGroup("/signature-vault")
            .MapAdminCompanySignatureVaultChildRoutes();

        group.MapGroup("/personalized-documents")
            // HU #12710 — sección reservada al SuperAdmin: la cabeza gestiona de sus hijas solo
            // Representantes y Mandatarios (Epic #12685).
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .MapAdminCompanyPersonalizedDocumentsChildRoutes();

        group.MapGroup("/deeds")
            .MapAdminCompanyDeedsChildRoutes();

        return app;
    }

    private static async Task<IResult?> GuardChildWriteAsync(
        ClaimsPrincipal user,
        Guid headTenantId,
        Guid childTenantId,
        ICompanyHierarchyRepository hierarchy,
        CancellationToken ct)
    {
        return await GroupHeadTenantAccess
            .EnsureHeadAndChildAsync(user, headTenantId, childTenantId, hierarchy, ct)
            .ConfigureAwait(false);
    }

    private static async Task<IResult> GetSettingsAsync(
        Guid headTenantId,
        Guid childTenantId,
        ClaimsPrincipal user,
        [FromServices] ICompanyHierarchyRepository hierarchy,
        [FromServices] GetTenantSettingsHandler handler,
        CancellationToken cancellationToken)
    {
        var forbid = await GuardChildWriteAsync(user, headTenantId, childTenantId, hierarchy, cancellationToken)
            .ConfigureAwait(false);
        if (forbid is not null)
        {
            return forbid;
        }

        var result = await handler
            .HandleAsync(new GetTenantSettingsQuery { TenantId = childTenantId }, cancellationToken)
            .ConfigureAwait(false);

        return result is null
            ? Results.NotFound(new { error = "NOT_FOUND" })
            : Results.Ok(result);
    }

    private static async Task<IResult> UpdateSettingsAsync(
        Guid headTenantId,
        Guid childTenantId,
        UpdateTenantSettingsRequest request,
        ClaimsPrincipal user,
        [FromServices] ICompanyHierarchyRepository hierarchy,
        [FromServices] UpdateTenantSettingsHandler handler,
        CancellationToken cancellationToken)
    {
        var forbid = await GuardChildWriteAsync(user, headTenantId, childTenantId, hierarchy, cancellationToken)
            .ConfigureAwait(false);
        if (forbid is not null)
        {
            return forbid;
        }

        var result = await handler.HandleAsync(
            new UpdateTenantSettingsCommand
            {
                TenantId = childTenantId,
                Request = request,
                ChangedBy = ResolveUserId(user),
            },
            cancellationToken).ConfigureAwait(false);

        return result.IsValid
            ? Results.Ok(result.Settings)
            : Results.Json(
                new { errors = result.Errors.Select(e => new { field = e.Field, message = e.Message }) },
                statusCode: StatusCodes.Status422UnprocessableEntity);
    }

    private static async Task<IResult> AddWhitelistAsync(
        Guid headTenantId,
        Guid childTenantId,
        AddWhitelistEmailsRequest request,
        ClaimsPrincipal user,
        [FromServices] ICompanyHierarchyRepository hierarchy,
        [FromServices] AddWhitelistEmailsHandler handler,
        CancellationToken cancellationToken)
    {
        var forbid = await GuardChildWriteAsync(user, headTenantId, childTenantId, hierarchy, cancellationToken)
            .ConfigureAwait(false);
        if (forbid is not null)
        {
            return forbid;
        }

        var result = await handler.HandleAsync(
            new AddWhitelistEmailsCommand
            {
                TenantId = childTenantId,
                Request = request,
                AddedBy = ResolveUserId(user),
            },
            cancellationToken).ConfigureAwait(false);

        return result.IsValid
            ? Results.Created(
                $"/api/v1/admin/companies/{headTenantId}/children/{childTenantId}/whitelist",
                new { added = result.AddedEmails, skipped = result.SkippedEmails })
            : Results.Json(
                new { errors = result.Errors.Select(e => new { field = e.Field, message = e.Message, value = e.Value }) },
                statusCode: StatusCodes.Status422UnprocessableEntity);
    }

    private static async Task<IResult> GetWhitelistAsync(
        Guid headTenantId,
        Guid childTenantId,
        ClaimsPrincipal user,
        [FromServices] ICompanyHierarchyRepository hierarchy,
        [FromServices] GetWhitelistHandler handler,
        CancellationToken cancellationToken)
    {
        var forbid = await GuardChildWriteAsync(user, headTenantId, childTenantId, hierarchy, cancellationToken)
            .ConfigureAwait(false);
        if (forbid is not null)
        {
            return forbid;
        }

        var result = await handler
            .HandleAsync(new GetWhitelistQuery { TenantId = childTenantId }, cancellationToken)
            .ConfigureAwait(false);

        return Results.Ok(result);
    }

    private static async Task<IResult> GetAuditLogAsync(
        Guid headTenantId,
        Guid childTenantId,
        ClaimsPrincipal user,
        [FromServices] ICompanyHierarchyRepository hierarchy,
        [FromServices] GetTenantAuditLogHandler handler,
        CancellationToken cancellationToken,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] DateOnly? fechaDesde = null,
        [FromQuery] DateOnly? fechaHasta = null,
        [FromQuery] string? campo = null,
        [FromQuery] string? valorAnterior = null,
        [FromQuery] string? operador = null,
        [FromQuery] string? campoClaves = null,
        [FromQuery] string? valorAnteriorAlternativas = null)
    {
        var forbid = await GuardChildWriteAsync(user, headTenantId, childTenantId, hierarchy, cancellationToken)
            .ConfigureAwait(false);
        if (forbid is not null)
        {
            return forbid;
        }

        return await TenantAuditLogResponses.ExecuteAsync(
            handler,
            new GetTenantAuditLogQuery
            {
                TenantId = childTenantId,
                Page = page,
                PageSize = pageSize,
                FechaDesde = fechaDesde,
                FechaHasta = fechaHasta,
                Campo = campo,
                ValorAnterior = valorAnterior,
                Operador = operador,
                CampoClaves = campoClaves,
                ValorAnteriorAlternativas = valorAnteriorAlternativas,
            },
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IResult> GetAuditLogPdfAsync(
        Guid headTenantId,
        Guid childTenantId,
        ClaimsPrincipal user,
        [FromServices] ICompanyHierarchyRepository hierarchy,
        [FromServices] GetTenantAuditLogHandler handler,
        [FromServices] Flit.Tramites.Domain.Repositories.IProcedureInstanceRepository nombres,
        [FromServices] Flit.Infrastructure.Documents.Tracking.ITrackingDocumentoPdfGenerator generator,
        [FromServices] ILoggerFactory loggerFactory,
        CancellationToken cancellationToken,
        [FromQuery] DateOnly? fechaDesde = null,
        [FromQuery] DateOnly? fechaHasta = null,
        [FromQuery] string? campo = null,
        [FromQuery] string? valorAnterior = null,
        [FromQuery] string? operador = null,
        [FromQuery] string? campoClaves = null,
        [FromQuery] string? valorAnteriorAlternativas = null)
    {
        var forbid = await GuardChildWriteAsync(user, headTenantId, childTenantId, hierarchy, cancellationToken)
            .ConfigureAwait(false);
        if (forbid is not null)
        {
            return forbid;
        }

        return await TenantAuditLogResponses.PdfAsync(
            handler,
            new GetTenantAuditLogQuery
            {
                TenantId = childTenantId,
                FechaDesde = fechaDesde,
                FechaHasta = fechaHasta,
                Campo = campo,
                ValorAnterior = valorAnterior,
                Operador = operador,
                CampoClaves = campoClaves,
                ValorAnteriorAlternativas = valorAnteriorAlternativas,
            },
            nombres, generator, loggerFactory.CreateLogger("TrackingDocumentoPdf"), cancellationToken).ConfigureAwait(false);
    }

    internal static Guid? ResolveUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirst("sub")?.Value
            ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        return Guid.TryParse(raw, out var id) ? id : null;
    }
}
