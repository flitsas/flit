using Flit.Admin.Application.Companies.MandateSigners.FlitSigners;
using Flit.Admin.Domain.Companies.MandateSigners;
using Flit.Api.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints;

/// <summary>
/// HU #15258 — Mandatario de FLIT (ficha única sin organismo). SOLO Super Admin: el admin de compañía y el de
/// organismo reciben 403. El documento y el correo son PII (Ley 1581): nunca en logs ni en mensajes de error.
/// </summary>
public static class AdminFlitMandateSignersEndpoints
{
    public static IEndpointRouteBuilder MapAdminFlitMandateSignersEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app
            .MapGroup("/api/v1/admin/mandate-signers/flit")
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithTags("Admin · Mandatarios");

        group.MapGet("", ListAsync)
            .WithName("AdminFlitMandateSignersList")
            .WithSummary("Lista los Mandatarios de FLIT");
        group.MapGet("/{mandateSignerId:guid}", GetAsync)
            .WithName("AdminFlitMandateSignersGet")
            .WithSummary("Consulta la ficha de un Mandatario de FLIT");
        group.MapPost("", CreateAsync)
            .WithName("AdminFlitMandateSignersCreate")
            .WithSummary("Registra un Mandatario de FLIT (queda pendiente de validación)");
        group.MapPut("/{mandateSignerId:guid}", UpdateAsync)
            .WithName("AdminFlitMandateSignersUpdate")
            .WithSummary("Edita un Mandatario de FLIT");
        group.MapPost("/{mandateSignerId:guid}/inactivate", InactivateAsync)
            .WithName("AdminFlitMandateSignersInactivate")
            .WithSummary("Inactiva un Mandatario de FLIT");
        group.MapPost("/{mandateSignerId:guid}/identity-validation/resend", ResendIdentityAsync)
            .WithName("AdminFlitMandateSignersResendIdentity")
            .WithSummary("Reenvía la validación de identidad del Mandatario de FLIT (un solo enlace)");

        return app;
    }

    private static async Task<IResult> ListAsync(
        [FromServices] FlitMandateSignerHandler handler, CancellationToken cancellationToken)
    {
        var signers = await handler.ListAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(new { data = signers.Select(Body) });
    }

    private static async Task<IResult> GetAsync(
        Guid mandateSignerId,
        [FromServices] FlitMandateSignerHandler handler,
        CancellationToken cancellationToken) =>
        ToResult(await handler.GetAsync(mandateSignerId, cancellationToken).ConfigureAwait(false));

    private static async Task<IResult> CreateAsync(
        FlitMandateSignerRequest request,
        HttpContext httpContext,
        [FromServices] FlitMandateSignerHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler
            .CreateAsync(request, MandateEndpointHelpers.ResolveUserId(httpContext.User), cancellationToken)
            .ConfigureAwait(false);
        return result is { Outcome: FlitMandateSignerOutcome.Ok, Signer: { } signer }
            ? Results.Created($"/api/v1/admin/mandate-signers/flit/{signer.Id}", new { data = Body(signer) })
            : ToResult(result);
    }

    private static async Task<IResult> UpdateAsync(
        Guid mandateSignerId,
        FlitMandateSignerRequest request,
        HttpContext httpContext,
        [FromServices] FlitMandateSignerHandler handler,
        CancellationToken cancellationToken) =>
        ToResult(await handler
            .UpdateAsync(mandateSignerId, request, MandateEndpointHelpers.ResolveUserId(httpContext.User), cancellationToken)
            .ConfigureAwait(false));

    private static async Task<IResult> InactivateAsync(
        Guid mandateSignerId,
        HttpContext httpContext,
        [FromServices] FlitMandateSignerHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler
            .InactivateAsync(mandateSignerId, MandateEndpointHelpers.ResolveUserId(httpContext.User), cancellationToken)
            .ConfigureAwait(false);
        return result.Outcome == FlitMandateSignerOutcome.Ok ? Results.NoContent() : ToResult(result);
    }

    private static async Task<IResult> ResendIdentityAsync(
        Guid mandateSignerId,
        [FromServices] ResendFlitMandateSignerIdentityHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(mandateSignerId, cancellationToken).ConfigureAwait(false);
        return result.Outcome switch
        {
            ResendFlitMandateSignerIdentityOutcome.Sent or ResendFlitMandateSignerIdentityOutcome.Queued => Results.Ok(new
            {
                identity = result.Outcome == ResendFlitMandateSignerIdentityOutcome.Sent ? "sent" : "queued",
                validationId = result.ValidationId,
                identityStatus = result.IdentityStatus,
                companies = result.Companies!.Select(c => new { companyTenantId = c.CompanyTenantId, name = c.Name }),
            }),
            ResendFlitMandateSignerIdentityOutcome.IdentidadYaAprobada => Results.Conflict(new
            {
                code = MandateSignerIdentityHttp.IdentidadYaAprobadaCode,
                message = "La identidad ya está aprobada y vigente.",
            }),
            ResendFlitMandateSignerIdentityOutcome.SinPlataforma => Results.Conflict(
                new { code = "plataforma_sin_compania", message = "No hay una compañía Plataforma (FLIT) activa." }),
            ResendFlitMandateSignerIdentityOutcome.ProveedorError => Results.Json(
                new { code = "proveedor_error", message = "El proveedor de identidad no pudo enviar la validación." },
                statusCode: StatusCodes.Status502BadGateway),
            _ => Results.NotFound(new { code = "mandatario_flit_no_encontrado", message = "No existe el Mandatario de FLIT." }),
        };
    }

    private static IResult ToResult(FlitMandateSignerResult result) => result.Outcome switch
    {
        FlitMandateSignerOutcome.Ok => Results.Ok(new { data = Body(result.Signer!) }),
        FlitMandateSignerOutcome.Invalid => Results.Json(
            new { errors = result.Errors!.Select(e => new { field = e.Field, message = e.Message }) },
            statusCode: StatusCodes.Status422UnprocessableEntity),
        FlitMandateSignerOutcome.Duplicate => Results.Conflict(
            new { code = "mandatario_flit_duplicado", message = FlitMandateSignerDuplicateException.DefaultMessage }),
        FlitMandateSignerOutcome.SinPlataforma => Results.Conflict(
            new { code = "plataforma_sin_compania", message = "No hay una compañía Plataforma (FLIT) activa." }),
        _ => Results.NotFound(new { code = "mandatario_flit_no_encontrado", message = "No existe el Mandatario de FLIT." }),
    };

    private static object Body(MandateSignerItem s) => new
    {
        id = s.Id,
        isFlit = true,
        fullName = s.FullName,
        documentType = s.DocumentType,
        documentNumber = s.DocumentNumber,
        email = s.Email,
        signerModel = s.SignerModel,
        signatureMethod = s.SignatureMethod,
        validityKind = s.ValidityKind,
        validFrom = s.ValidFrom,
        validTo = s.ValidTo,
        isActive = s.IsActive,
        identityStatus = s.IdentityStatus,
        identityValidUntil = s.IdentityValidUntil,
        integrityHash = s.IntegrityHash,
        registeredAt = s.RegisteredAt,
    };
}
