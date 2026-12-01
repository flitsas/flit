using System.Net;
using Flit.Api.RateLimiting;
using Flit.Tramites.Application.UseCases.ProcedureInstances.ManualCapture;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Flit.Api.Endpoints.Public;

/// <summary>
/// Endpoints PÚBLICOS de la captura manual de identidad (Feature #13281 B, Épica #13202): el cliente abre su enlace
/// <c>/verificacion/[token]</c>, ve sus datos, acepta el consentimiento y (HU #13290) envía rostro, documento y firma.
/// Sin auth ni tenant header: el token (alta entropía, solo su hash en BD) es la credencial. Un token desconocido,
/// regenerado o de otro proveedor responde 404 genérico (sin revelar si existió). Errores: <c>{ code, message }</c>
/// (contrato §2). Limitado por IP con la policy <c>manual-capture</c>. Rutas independientes de <c>/public/biometric/{token}</c>
/// (proveedor mock), que no se toca.
/// </summary>
internal static class PublicManualCaptureEndpoints
{
    internal sealed record ManualCaptureError(string Code, string Message);

    internal sealed record ManualConsentRequest(bool Accepted, string? TextVersion);

    /// <summary>Épica #14777 — cuerpo de la solicitud de ayuda: la novedad en texto libre y el paso desde el que se pide.</summary>
    internal sealed record ManualHelpRequest(string? Novedad, string? Paso);

    internal sealed record ManualHelpFieldError(string Field, string Message);

    internal sealed record ManualHelpValidationResponse(IReadOnlyList<ManualHelpFieldError> Errors);

    internal static IEndpointRouteBuilder MapPublicManualCaptureEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/public/manual-capture/{token}", async (
            string token,
            GetManualCaptureHandler handler,
            CancellationToken ct) =>
        {
            var (result, error) = await handler.HandleAsync(token, ct);
            return error is null ? Results.Ok(result) : Error(error);
        })
        .WithName("GetPublicManualCapture")
        .WithSummary("Datos de la sesión de captura manual (por token)")
        .AllowAnonymous()
        .RequireRateLimiting(ManualCaptureRateLimit.PolicyName)
        .Produces<ManualCaptureViewDto>(StatusCodes.Status200OK)
        .Produces<ManualCaptureError>(StatusCodes.Status404NotFound)
        .Produces<ManualCaptureError>(StatusCodes.Status409Conflict)
        .Produces<ManualCaptureError>(StatusCodes.Status410Gone);

        // Fecha y hora las toma el servidor y la IP se resuelve aquí: el cuerpo NUNCA trae ninguna de las dos.
        app.MapPost("/api/v1/public/manual-capture/{token}/consent", async (
            string token,
            ManualConsentRequest? body,
            HttpContext http,
            RegistrarConsentimientoManualHandler handler,
            CancellationToken ct) =>
        {
            var command = new RegistrarConsentimientoManualCommand(
                token, body?.Accepted ?? false, body?.TextVersion, ResolveClientIp(http));
            var error = await handler.HandleAsync(command, ct);
            return error is null ? Results.NoContent() : Error(error);
        })
        .WithName("AcceptPublicManualCaptureConsent")
        .WithSummary("Registra el consentimiento biométrico de la captura manual")
        .AllowAnonymous()
        .DisableAntiforgery()
        .RequireRateLimiting(ManualCaptureRateLimit.PolicyName)
        .Produces(StatusCodes.Status204NoContent)
        .Produces<ManualCaptureError>(StatusCodes.Status400BadRequest)
        .Produces<ManualCaptureError>(StatusCodes.Status404NotFound)
        .Produces<ManualCaptureError>(StatusCodes.Status409Conflict)
        .Produces<ManualCaptureError>(StatusCodes.Status410Gone);

        // HU #13290 — un solo POST final multipart con los 4 archivos. Se leen del IFormFileCollection por nombre de campo
        // (mismo motivo que /public/biometric: Swashbuckle no soporta IFormFile como parámetro). Antiforgery deshabilitado
        // (público). Tope de la petición completa: Kestrel responde 413 al excederlo.
        app.MapPost("/api/v1/public/manual-capture/{token}/submit", async (
            string token,
            IFormFileCollection files,
            HttpContext http,
            EnviarCapturaManualHandler handler,
            CancellationToken ct) =>
        {
            await using var rostro = files["rostro"]?.OpenReadStream();
            await using var anverso = files["anverso"]?.OpenReadStream();
            await using var reverso = files["reverso"]?.OpenReadStream();
            await using var firma = files["firma"]?.OpenReadStream();
            // Épica #14777 — fotos opcionales de la prueba de vida.
            await using var vidaDerecha = files["vida_derecha"]?.OpenReadStream();
            await using var vidaIzquierda = files["vida_izquierda"]?.OpenReadStream();

            var ua = http.Request.Headers.UserAgent.ToString();
            var command = new EnviarCapturaManualCommand(
                token,
                Upload(files["rostro"], rostro),
                Upload(files["anverso"], anverso),
                Upload(files["reverso"], reverso),
                Upload(files["firma"], firma),
                string.IsNullOrWhiteSpace(ua) ? null : ua,
                // HU #14310 — campo de formulario opcional; se sanea en el caso de uso (lista cerrada, nunca rechaza).
                ReadValidacionFotos(http),
                Upload(files["vida_derecha"], vidaDerecha),
                Upload(files["vida_izquierda"], vidaIzquierda));

            var (result, error) = await handler.HandleAsync(command, ct);
            return error is null ? Results.Ok(result) : Error(error);
        })
        .WithName("SubmitPublicManualCapture")
        .WithSummary("Envía rostro, anverso, reverso, firma y (opcional) las 2 fotos de la prueba de vida de la captura manual")
        .AllowAnonymous()
        .DisableAntiforgery()
        .WithMetadata(new RequestSizeLimitAttribute(ManualCaptureImages.MaxRequestBytes))
        .RequireRateLimiting(ManualCaptureRateLimit.PolicyName)
        .Produces<EnviarCapturaManualResult>(StatusCodes.Status200OK)
        .Produces<ManualCaptureError>(StatusCodes.Status404NotFound)
        .Produces<ManualCaptureError>(StatusCodes.Status409Conflict)
        .Produces<ManualCaptureError>(StatusCodes.Status410Gone)
        .Produces<ManualCaptureError>(StatusCodes.Status413PayloadTooLarge)
        .Produces<ManualCaptureError>(StatusCodes.Status415UnsupportedMediaType)
        .Produces<ManualCaptureError>(StatusCodes.Status422UnprocessableEntity);

        // Épica #14777 — el cliente pide ayuda desde su enlace. Acepta enlaces vencidos, reemplazados por el flujo o en estado
        // terminal (por eso NO usa el resolutor con vigencia). Solo persiste y encola: el correo a soporte y el ticket se
        // despachan en segundo plano. La IP la resuelve el servidor.
        app.MapPost("/api/v1/public/manual-capture/{token}/help", async (
            string token,
            ManualHelpRequest? body,
            HttpContext http,
            SolicitarAyudaCapturaManualHandler handler,
            CancellationToken ct) =>
        {
            var (result, error, fieldErrors) = await handler.HandleAsync(
                new SolicitarAyudaCapturaManualCommand(token, body?.Novedad, body?.Paso, ResolveClientIp(http)), ct);

            if (error is null)
                return Results.Json(result, statusCode: StatusCodes.Status202Accepted);

            return error switch
            {
                ManualCaptureErrors.CuerpoInvalido => Results.Json(
                    new ManualHelpValidationResponse(
                        [.. (fieldErrors ?? []).Select(e => new ManualHelpFieldError(e.Field, e.Message))]),
                    statusCode: StatusCodes.Status400BadRequest),
                ManualCaptureErrors.DemasiadasSolicitudes => Json(
                    error, "Ya enviaste varias solicitudes. Intenta de nuevo más tarde.", StatusCodes.Status429TooManyRequests),
                _ => Error(error),
            };
        })
        .WithName("RequestPublicManualCaptureHelp")
        .WithSummary("Solicitud de ayuda del cliente en la captura manual (se despacha en segundo plano)")
        .AllowAnonymous()
        .DisableAntiforgery()
        // Endpoint público: el cuerpo legítimo son ~1 KB de texto; 8 KB de tope (413 al excederlo) frena el abuso.
        .WithMetadata(new RequestSizeLimitAttribute(8 * 1024))
        .RequireRateLimiting(ManualCaptureRateLimit.PolicyName)
        .Produces<SolicitarAyudaCapturaManualResult>(StatusCodes.Status202Accepted)
        .Produces<ManualHelpValidationResponse>(StatusCodes.Status400BadRequest)
        .Produces<ManualCaptureError>(StatusCodes.Status404NotFound)
        .Produces<ManualCaptureError>(StatusCodes.Status413PayloadTooLarge)
        .Produces<ManualCaptureError>(StatusCodes.Status429TooManyRequests);

        return app;
    }

    /// <summary>Campo <c>validacionFotos</c> del formulario ya parseado por el binding de <c>IFormFileCollection</c>; nunca lanza.</summary>
    private static string? ReadValidacionFotos(HttpContext http) =>
        http.Request.HasFormContentType && http.Request.Form.TryGetValue("validacionFotos", out var v) ? v.ToString() : null;

    private static ManualCaptureUpload? Upload(IFormFile? file, Stream? stream) =>
        file is null || stream is null ? null : new ManualCaptureUpload(stream, file.Length);

    /// <summary>
    /// IP del cliente con el mismo criterio del proyecto (<c>HttpAuditContextAccessor</c> y los límites de tasa): primer hop de
    /// <c>X-Forwarded-For</c> que sella el borde, o la conexión. Solo se guarda si es una IP válida (nada de texto libre).
    /// </summary>
    internal static string? ResolveClientIp(HttpContext http)
    {
        var candidate = PublicBrandingRateLimit.ResolvePartitionKey(http);
        return IPAddress.TryParse(candidate, out var ip) ? ip.ToString() : http.Connection.RemoteIpAddress?.ToString();
    }

    internal static IResult Error(string code) => code switch
    {
        ManualCaptureErrors.NotFound => Json(code, "Enlace de captura no encontrado.", StatusCodes.Status404NotFound),
        ManualCaptureErrors.Expirada => Json(code, "El enlace de captura expiró.", StatusCodes.Status410Gone),
        ManualCaptureErrors.EstadoInvalido => Json(code, "El enlace ya no admite capturas.", StatusCodes.Status409Conflict),
        ManualCaptureErrors.ConsentimientoRequerido => Json(code, "Falta aceptar el consentimiento.", StatusCodes.Status409Conflict),
        ManualCaptureErrors.ConsentimientoNoAceptado => Json(code, "Debe aceptar el consentimiento para continuar.", StatusCodes.Status400BadRequest),
        ManualCaptureErrors.VersionTextoInvalida => Json(code, "La versión del texto de consentimiento no es la vigente.", StatusCodes.Status400BadRequest),
        ManualCaptureErrors.FirmaRequerida => Json(code, "La firma es obligatoria.", StatusCodes.Status422UnprocessableEntity),
        ManualCaptureErrors.ArchivoRequerido => Json(code, "Faltan imágenes: se requieren rostro, anverso y reverso.", StatusCodes.Status422UnprocessableEntity),
        ManualCaptureErrors.TipoNoSoportado => Json(code, "Formato de imagen no admitido (JPEG, PNG o WebP; la firma, PNG).", StatusCodes.Status415UnsupportedMediaType),
        ManualCaptureErrors.ArchivoDemasiadoGrande => Json(code, "Una imagen supera el tamaño máximo permitido.", StatusCodes.Status413PayloadTooLarge),
        _ => Json(code, "No se pudo procesar la solicitud.", StatusCodes.Status422UnprocessableEntity),
    };

    private static IResult Json(string code, string message, int status) =>
        Results.Json(new ManualCaptureError(code, message), statusCode: status);
}
