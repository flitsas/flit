using System.Security.Claims;
using Flit.Admin.Application.Plataforma.CargaDocumentosOcr;
using Flit.Api.Authorization;
using Flit.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Flit.Api.Endpoints;

/// <summary>
/// Administración → Plataforma → Carga masiva de documentos: interruptor de OCR y límite de zip (Épica #14676, Feature #15008, HU #15009,
/// ADR-0100). Solo el Super Admin FLIT: el permiso <c>carga_documentos_ocr.manage</c> se siembra únicamente para él. El valor es global
/// (todas las compañías), arranca encendido y con zip de 200 MB, y cada cambio exige un motivo y queda en la auditoría de Plataforma
/// (nunca en el historial de una empresa). No toca el OCR dentro del trámite.
/// </summary>
public static class AdminCargaDocumentosOcrEndpoints
{
    public const string ManagePermission = "carga_documentos_ocr.manage";

    public static IEndpointRouteBuilder MapAdminCargaDocumentosOcrEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app
            .MapGroup("/api/v1/admin/platform/carga-documentos-ocr")
            .RequirePermission(ManagePermission)
            .WithTags("Admin · Plataforma · Carga masiva de documentos");

        group.MapGet("", GetAsync)
            .WithName("AdminCargaDocumentosOcrGet")
            .WithSummary("Valor vigente del OCR de la carga masiva y del límite de zip")
            .Produces<CargaDocumentosOcrResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        group.MapPut("", SaveAsync)
            .WithName("AdminCargaDocumentosOcrSave")
            .WithSummary("Enciende o apaga el OCR de la carga masiva y/o fija el límite de zip; el motivo es obligatorio")
            .Produces<CargaDocumentosOcrResponse>(StatusCodes.Status200OK)
            .Produces<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        return app;
    }

    private static async Task<IResult> GetAsync([FromServices] GetCargaDocumentosOcrHandler handler, CancellationToken ct) =>
        Results.Ok(CargaDocumentosOcrResponse.From(await handler.HandleAsync(ct).ConfigureAwait(false)));

    private static async Task<IResult> SaveAsync(
        [FromBody] SaveCargaDocumentosOcrRequest? request,
        ClaimsPrincipal user,
        [FromServices] SaveCargaDocumentosOcrHandler handler,
        [FromServices] FlitDbContext db,
        CancellationToken ct)
    {
        var actorId = AdminRuntConfirmationEndpoints.ResolveUserId(user);
        var actorName = await ActorNameAsync(user, actorId, db, ct).ConfigureAwait(false);
        var result = await handler.HandleAsync(
            new SaveCargaDocumentosOcrCommand(request?.Habilitado, request?.MaxZipMb, request?.Motivo, actorId, actorName), ct).ConfigureAwait(false);

        return result.Outcome == SaveCargaDocumentosOcrOutcome.Ok
            ? Results.Ok(CargaDocumentosOcrResponse.From(result.Settings!))
            : Results.ValidationProblem(result.Errors.ToDictionary(e => e.Key, e => e.Value));
    }

    /// <summary>Nombre visible de quien cambia: el del usuario en la base; si no se encuentra, el correo del token.</summary>
    private static async Task<string?> ActorNameAsync(ClaimsPrincipal user, Guid? actorId, FlitDbContext db, CancellationToken ct)
    {
        if (actorId is { } id)
        {
            string? nombre = null;
            try
            {
                nombre = await db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => u.DisplayName).FirstOrDefaultAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // El nombre es solo para mostrar: si no se puede leer, el cambio sigue con el correo del token.
            }

            if (!string.IsNullOrWhiteSpace(nombre))
                return nombre;
        }

        return user.FindFirst("email")?.Value ?? user.FindFirst(ClaimTypes.Email)?.Value;
    }
}

/// <summary>
/// Cuerpo del PUT: <c>habilitado</c> y <c>maxZipMb</c> son opcionales (al menos uno; el que falta no cambia); <c>motivo</c> es
/// obligatorio (1 a 500 caracteres recortado).
/// </summary>
public sealed record SaveCargaDocumentosOcrRequest(bool? Habilitado, int? MaxZipMb, string? Motivo);

/// <summary>Valor vigente. <c>motivo</c>, <c>actualizadoPorNombre</c> y <c>actualizadoEn</c> son nulos si nunca se cambió.</summary>
public sealed record CargaDocumentosOcrResponse(bool Habilitado, int MaxZipMb, string? Motivo, string? ActualizadoPorNombre, DateTimeOffset? ActualizadoEn)
{
    internal static CargaDocumentosOcrResponse From(CargaDocumentosOcrSettings s) => new(s.Enabled, s.MaxZipMb, s.Reason, s.UpdatedByName, s.UpdatedAt);
}
