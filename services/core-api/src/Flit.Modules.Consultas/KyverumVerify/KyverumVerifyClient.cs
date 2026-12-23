using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Flit.Tramites.Application.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Flit.Infrastructure.Kyverum;

/// <summary>
/// Cliente HTTP de Kyverum Verify (HU #10233). Crea una validación remota (<c>POST /v1/validations</c>)
/// y devuelve la URL de captura. El secreto con el que Kyverum firma el webhook se lee del campo
/// <c>webhookSecret</c> de la RESPUESTA de creación (ver <c>KyverumCreateValidationResponse</c>) y el
/// handler lo persiste cifrado; <see cref="KyverumOptions.WebhookSecret"/> es solo el valor de respaldo
/// configurado por tenant en el dashboard.
/// <para>PENDIENTE DE CONFIRMAR CON EL PROVEEDOR (HU #10943): si ese <c>webhookSecret</c> es único por
/// verificación o el mismo valor de tenant en todas las respuestas. De ello depende que el descarte de
/// webhooks del intento anterior tras un reenvío —que se apoya en rotar el secreto persistido— realmente
/// invalide la firma vieja. Si resultara estático, hay que buscar otra señal de correlación: el payload
/// del webhook NO trae el id de verificación.</para>
/// Errores se
/// mapean a <see cref="KyverumVerifyException"/> SIN incluir nunca la API key ni el secreto (AC7):
/// 4xx ⇒ definitivo (502); 5xx/timeout/red/respuesta inválida ⇒ transitorio (503).
/// </summary>
internal sealed class KyverumVerifyClient(
    HttpClient http,
    IOptions<KyverumOptions> options,
    ILogger<KyverumVerifyClient> logger) : IKyverumVerifyClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly KyverumOptions _options = options.Value;

    public async Task<KyverumVerifyStartResult> StartVerificationAsync(KyverumVerifyStartRequest request, CancellationToken ct)
    {
        var body = new KyverumCreateValidationBody(
            ExternalRef: request.ProcedureInstanceId?.ToString("D") ?? string.Empty,
            Metadata: new KyverumMetadata(request.Parte),
            // El webhook de Kyverum no repite nuestro id en el cuerpo: lo incrustamos en la URL de callback
            // para poder correlacionar la notificación con la validación.
            WebhookUrl: BuildWebhookUrl(request.CorrelationId),
            Subjects:
            [
                new KyverumSubject(
                    Rol: string.IsNullOrWhiteSpace(request.Parte) ? "titular" : request.Parte!,
                    Nombre: request.Nombre,
                    TipoDoc: request.TipoDoc,
                    Documento: request.Documento,
                    // Kyverum notifica al sujeto el enlace de captura usando este correo (subjects[].email).
                    Email: string.IsNullOrWhiteSpace(request.Email) ? null : request.Email),
            ]);

        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, "/v1/validations")
            {
                Content = JsonContent.Create(body, options: JsonOptions),
            };
            if (!string.IsNullOrWhiteSpace(_options.ApiKey))
                message.Headers.Authorization = new AuthenticationHeaderValue(_options.AuthScheme, _options.ApiKey);
            message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            // Idempotencia del create en Kyverum (evita validaciones duplicadas ante reintentos).
            message.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString("D"));

            using var response = await http.SendAsync(message, ct);

            if (!response.IsSuccessStatusCode)
            {
                // Loguea el cuerpo de error de Kyverum (no contiene nuestra API key) para diagnóstico.
                var errorBody = await SafeReadBodyAsync(response, ct);
                var transient = (int)response.StatusCode >= 500;
                KyverumLog.ProviderError(logger, (int)response.StatusCode, errorBody);
                throw new KyverumVerifyException(
                    transient
                        ? $"Kyverum no disponible ({(int)response.StatusCode})."
                        : $"Kyverum rechazó la solicitud ({(int)response.StatusCode}).",
                    transient);
            }

            var payload = await response.Content.ReadFromJsonAsync<KyverumCreateValidationResponse>(JsonOptions, ct);
            var captureUrl = payload?.CaptureLinks is { Count: > 0 } links ? links[0].CaptureUrl : null;
            if (payload is null || string.IsNullOrWhiteSpace(payload.Id) || string.IsNullOrWhiteSpace(captureUrl))
                throw new KyverumVerifyException("Respuesta inválida de Kyverum.", transient: false);

            var status = string.IsNullOrWhiteSpace(payload.Status) ? "pending" : payload.Status!;
            var sanitized = JsonSerializer.Serialize(new
            {
                id = payload.Id,
                status,
                proveedor = "kyverum",
            });

            // El secreto del webhook viene en la respuesta del create (firma los callbacks). Puede ser
            // vacío si el plan/tenant no lo expone; en ese caso el webhook fallará cerrado (401).
            // `expiresAt` es el vencimiento REAL del enlace de captura (puede ser null si el plan no lo expone).
            return new KyverumVerifyStartResult(
                payload.Id!, captureUrl!, payload.WebhookSecret ?? string.Empty, status, sanitized, payload.ExpiresAt);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            throw new KyverumVerifyException("Timeout consultando Kyverum.", transient: true);
        }
        catch (HttpRequestException ex)
        {
            throw new KyverumVerifyException($"Error de red consultando Kyverum: {ex.Message}", transient: true);
        }
        catch (JsonException)
        {
            throw new KyverumVerifyException("No se pudo interpretar la respuesta de Kyverum.", transient: false);
        }
    }

    public async Task<KyverumVerifyStatus?> GetStatusAsync(string verificationId, string? parte, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(verificationId))
            throw new KyverumVerifyException("Falta el id de la validación de Kyverum.", transient: false);

        try
        {
            using var message = new HttpRequestMessage(
                HttpMethod.Get, $"/v1/validations/{Uri.EscapeDataString(verificationId)}");
            if (!string.IsNullOrWhiteSpace(_options.ApiKey))
                message.Headers.Authorization = new AuthenticationHeaderValue(_options.AuthScheme, _options.ApiKey);
            message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var response = await http.SendAsync(message, ct);

            if (response.StatusCode == HttpStatusCode.NotFound)
                return null; // Kyverum no conoce ese id.

            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await SafeReadBodyAsync(response, ct);
                var transient = (int)response.StatusCode >= 500;
                KyverumLog.ProviderError(logger, (int)response.StatusCode, errorBody);
                throw new KyverumVerifyException(
                    transient
                        ? $"Kyverum no disponible al consultar el estado ({(int)response.StatusCode})."
                        : $"Kyverum rechazó la consulta de estado ({(int)response.StatusCode}).",
                    transient);
            }

            var payload = await response.Content.ReadFromJsonAsync<KyverumStatusResponse>(JsonOptions, ct);
            if (payload is null || string.IsNullOrWhiteSpace(payload.Status))
                throw new KyverumVerifyException("Respuesta de estado inválida de Kyverum.", transient: false);

            // Kyverum permite REINTENTOS dentro de una misma validación (p.ej. 3 intentos) y reporta `result`
            // (aprobado/rechazado) tras CADA intento, no solo al agotar los reintentos — el status top-level
            // "rechazado" NO es de fiar como señal de cierre: Kyverum lo emite igual en un intento intermedio.
            // La ÚNICA señal fiable de cierre real es `result.closedAt` (no-null solo cuando la validación
            // CERRÓ en el proveedor). Por eso:
            //   - aprobado=true            → "aprobado" (terminal, siempre).
            //   - rechazo CON closedAt     → "rechazado". Tampoco es terminal por sí solo: Kyverum trae closedAt
            //                                también tras un intento intermedio; el reconciliador solo cierra con
            //                                los intentos agotados (IdentityValidationReconciler).
            //   - rechazo SIN closedAt     → "rechazado_intento" (no terminal: el reconciliador decide con
            //                                el conteo de intentos autoritativo del webhook).
            // "rechazo" cubre tanto `result.aprobado=false` como el status top-level `rechazado` — ambas son
            // la MISMA señal de Kyverum leída de dos formas; antes se interpretaban distinto y el status
            // top-level se trataba (mal) como terminal incondicional (Bug #11503).
            // Riesgo residual ACEPTADO: si Kyverum cerrara sin `closedAt`, la validación seguiría "abierta"
            // hasta que el conteo de intentos del webhook la agote (`rechazado_intento`/`default` ya
            // terminalizan con Attempts >= MaxAttempts) o expire — degradación seguido de "tarda", no de
            // "congela mal" (que era el bug original).
            var subject = SelectStatusSubject(payload.Subjects, parte);
            var resultSubject = SelectStatusSubject(payload.Result?.Subjects, parte);

            var closedAt = payload.Result?.ClosedAt;
            var hasClosedSignal = !string.IsNullOrWhiteSpace(closedAt);
            var isRechazo = payload.Result?.Aprobado == false
                || string.Equals(payload.Status, "rechazado", StringComparison.OrdinalIgnoreCase);

            string effectiveStatus;
            if (payload.Result?.Aprobado == true)
                effectiveStatus = "aprobado";
            // Bug #15224 — un enlace vencido (o cancelado en el panel de Verify) llega como «expirado» con aprobado=false:
            // no es un intento fallido de la persona.
            else if (string.Equals(payload.Status, "expirado", StringComparison.OrdinalIgnoreCase))
                effectiveStatus = "expirado";
            else if (isRechazo)
                effectiveStatus = hasClosedSignal ? "rechazado" : "rechazado_intento";
            else
                effectiveStatus = payload.Status!; // en_proceso/enviado/aprobado/expirado (compat)

            var score = resultSubject?.Score ?? subject?.Score;
            var attemptAt = subject?.ValidadoAt ?? resultSubject?.ValidadoAt; // clave de dedup/conteo del intento
            var motivo = subject?.Motivo;
            // Serie/hash del certificado (HU #10488): prioriza el subject del veredicto (result) sobre el
            // del último intento. Kyverum puede no exponerlo en el GET → null (el webhook es la fuente primaria).
            var firmaSerie = resultSubject?.FirmaSerie ?? subject?.FirmaSerie;

            // Trazabilidad SIN OCR/PII: estados/score/fecha (NUNCA datosExtraidos). `closed_at` es la marca de
            // tiempo que discrimina rechazo de intento vs. cierre real (nunca PII).
            var sanitized = JsonSerializer.Serialize(new
            {
                status = effectiveStatus,
                provider_status = payload.Status,
                result_aprobado = payload.Result?.Aprobado,
                closed_at = closedAt,
                subject_status = subject?.Status,
                // Motivo del ÚLTIMO intento (para mostrar "reintentando: <motivo>" mientras sigue abierta).
                subject_motivo = subject?.Motivo,
                score,
                validado_at = attemptAt, // = AttemptAt: clave de dedup/conteo del intento (consistente)
                firma_serie = firmaSerie,
                proveedor = "kyverum",
            });

            return new KyverumVerifyStatus(effectiveStatus, score, sanitized, attemptAt, motivo, firmaSerie, subject?.Intentos, subject?.MaxIntentos);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            throw new KyverumVerifyException("Timeout consultando el estado en Kyverum.", transient: true);
        }
        catch (HttpRequestException ex)
        {
            throw new KyverumVerifyException($"Error de red consultando el estado en Kyverum: {ex.Message}", transient: true);
        }
        catch (JsonException)
        {
            throw new KyverumVerifyException("No se pudo interpretar el estado de Kyverum.", transient: false);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// Dos llamadas: el GET para obtener el id del sujeto (el reissue va por <c>subjects/{subjectId}</c>) y el estado
    /// actual (si ya quedó aprobada no se reenvía), y luego el POST de reissue. Un 409 también significa aprobada.
    /// El enlace anterior deja de funcionar en Kyverum; el secreto del webhook no viene en la respuesta y no se toca.
    /// </remarks>
    public Task<KyverumReissueResult> ReissueAsync(string verificationId, CancellationToken ct) =>
        ReemitirAsync(verificationId, ct);

    /// <inheritdoc />
    /// <remarks>
    /// <c>POST /v1/validations/{id}/cancel</c> (contrato 22/12/2026). Un 409 significa que ya estaba cerrada, aprobada o con fotos en
    /// análisis: se consulta para saber cuál. Solo en el último caso el enlace sigue vivo y se informa como fallo reintentable.
    /// </remarks>
    public async Task<KyverumReissueResult> AnularEnlaceAsync(string verificationId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(verificationId))
            throw new KyverumVerifyException("Falta el id de la validación de Kyverum.", transient: false);

        var idEscapado = Uri.EscapeDataString(verificationId);
        try
        {
            using var cancel = new HttpRequestMessage(HttpMethod.Post, $"/v1/validations/{idEscapado}/cancel")
            {
                Content = JsonContent.Create(new KyverumCancelBody(MotivoCancelacion), options: JsonOptions),
            };
            AplicarCabeceras(cancel);
            using var response = await http.SendAsync(cancel, ct);
            if (response.IsSuccessStatusCode)
                return Anulado();
            if (response.StatusCode == HttpStatusCode.NotFound)
                return KyverumReissueResult.NoExiste();
            if (response.StatusCode != HttpStatusCode.Conflict)
                throw await ErrorDeProveedorAsync(response, "cancelar la validación", ct);

            using var getMessage = new HttpRequestMessage(HttpMethod.Get, $"/v1/validations/{idEscapado}");
            AplicarCabeceras(getMessage);
            using var getResponse = await http.SendAsync(getMessage, ct);
            if (!getResponse.IsSuccessStatusCode)
                throw await ErrorDeProveedorAsync(getResponse, "consultar la validación que no se pudo cancelar", ct);
            var estado = await getResponse.Content.ReadFromJsonAsync<KyverumStatusResponse>(JsonOptions, ct)
                ?? throw new KyverumVerifyException("Respuesta de estado inválida de Kyverum.", transient: false);
            if (EstaAprobada(estado))
                return KyverumReissueResult.Aprobada();
            // Cerrada sin aprobar (vencida, cancelada, reemplazada o rechazada): el enlace ya no sirve.
            if (string.Equals(estado.Status, "expirado", StringComparison.OrdinalIgnoreCase)
                || string.Equals(estado.Status, "rechazado", StringComparison.OrdinalIgnoreCase))
                return Anulado();
            throw new KyverumVerifyException("Kyverum está analizando las fotos; repite en unos minutos.", transient: true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            throw new KyverumVerifyException("Timeout cancelando la validación en Kyverum.", transient: true);
        }
        catch (HttpRequestException ex)
        {
            throw new KyverumVerifyException($"Error de red cancelando la validación en Kyverum: {ex.Message}", transient: true);
        }
        catch (JsonException)
        {
            throw new KyverumVerifyException("No se pudo interpretar la respuesta de Kyverum.", transient: false);
        }
    }

    private const string MotivoCancelacion = "FLIT activó la validación manual";

    private static KyverumReissueResult Anulado() => KyverumReissueResult.Reemitido(string.Empty, false);

    private static bool EstaAprobada(KyverumStatusResponse estado) =>
        estado.Result?.Aprobado == true
        || string.Equals(estado.Status, "aprobado", StringComparison.OrdinalIgnoreCase)
        || estado.Subjects?.Any(s => string.Equals(s.Status, "aprobado", StringComparison.OrdinalIgnoreCase)) == true;

    private async Task<KyverumReissueResult> ReemitirAsync(string verificationId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(verificationId))
            throw new KyverumVerifyException("Falta el id de la validación de Kyverum.", transient: false);

        var idEscapado = Uri.EscapeDataString(verificationId);
        try
        {
            using var getMessage = new HttpRequestMessage(HttpMethod.Get, $"/v1/validations/{idEscapado}");
            AplicarCabeceras(getMessage);
            using var getResponse = await http.SendAsync(getMessage, ct);
            if (getResponse.StatusCode == HttpStatusCode.NotFound)
                return KyverumReissueResult.NoExiste();
            if (!getResponse.IsSuccessStatusCode)
                throw await ErrorDeProveedorAsync(getResponse, "consultar la validación antes de reenviarla", ct);

            var estado = await getResponse.Content.ReadFromJsonAsync<KyverumStatusResponse>(JsonOptions, ct);
            if (estado is null)
                throw new KyverumVerifyException("Respuesta de estado inválida de Kyverum.", transient: false);
            if (EstaAprobada(estado))
                return KyverumReissueResult.Aprobada();
            // Una cancelada o reemplazada no admite reenvío (409): para quien reenvía ya no existe y debe crear otra.
            if (estado.Result?.Cancelada == true || estado.Result?.Reemplazada == true)
                return KyverumReissueResult.NoExiste();

            // Una validación creada por FLIT tiene un solo sujeto: se toma el primero con id.
            var subjectId = estado.Subjects?.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.Id))?.Id;
            if (subjectId is null)
                throw new KyverumVerifyException("Kyverum no informó el sujeto de la validación.", transient: false);

            // enviarCorreo: true ⇒ Kyverum manda el enlace al correo que ya tiene registrado. Si FLIT cambió el correo,
            // el llamador no usa este camino (ver PrevalidacionResendService).
            using var postMessage = new HttpRequestMessage(
                HttpMethod.Post,
                $"/v1/validations/{idEscapado}/subjects/{Uri.EscapeDataString(subjectId)}/reissue")
            {
                Content = JsonContent.Create(new KyverumReissueBody(EnviarCorreo: true), options: JsonOptions),
            };
            AplicarCabeceras(postMessage);
            using var postResponse = await http.SendAsync(postMessage, ct);
            if (postResponse.StatusCode == HttpStatusCode.Conflict)
                return KyverumReissueResult.Aprobada();
            if (postResponse.StatusCode == HttpStatusCode.NotFound)
                return KyverumReissueResult.NoExiste();
            if (!postResponse.IsSuccessStatusCode)
                throw await ErrorDeProveedorAsync(postResponse, "reenviar el enlace", ct);

            var reemision = await postResponse.Content.ReadFromJsonAsync<KyverumReissueResponse>(JsonOptions, ct);
            if (string.IsNullOrWhiteSpace(reemision?.CaptureUrl))
                throw new KyverumVerifyException("Kyverum no devolvió el enlace de captura del reenvío.", transient: false);

            return KyverumReissueResult.Reemitido(reemision.CaptureUrl, reemision.Enviado == true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            throw new KyverumVerifyException("Timeout reenviando la validación en Kyverum.", transient: true);
        }
        catch (HttpRequestException ex)
        {
            throw new KyverumVerifyException($"Error de red reenviando la validación en Kyverum: {ex.Message}", transient: true);
        }
        catch (JsonException)
        {
            throw new KyverumVerifyException("No se pudo interpretar la respuesta de reenvío de Kyverum.", transient: false);
        }
    }

    private void AplicarCabeceras(HttpRequestMessage message)
    {
        if (!string.IsNullOrWhiteSpace(_options.ApiKey))
            message.Headers.Authorization = new AuthenticationHeaderValue(_options.AuthScheme, _options.ApiKey);
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    /// <summary>Error transitorio (5xx) o definitivo (4xx) sin la API key ni el cuerpo completo.</summary>
    private async Task<KyverumVerifyException> ErrorDeProveedorAsync(HttpResponseMessage response, string accion, CancellationToken ct)
    {
        var transient = (int)response.StatusCode >= 500;
        KyverumLog.ProviderError(logger, (int)response.StatusCode, await SafeReadBodyAsync(response, ct));
        return new KyverumVerifyException(
            transient
                ? $"Kyverum no disponible al {accion} ({(int)response.StatusCode})."
                : $"Kyverum rechazó {accion} ({(int)response.StatusCode}).",
            transient);
    }

    /// <summary>Subject de la parte (match por rol, case-insensitive); si no, el primero del arreglo.</summary>
    private static KyverumStatusSubject? SelectStatusSubject(IReadOnlyList<KyverumStatusSubject>? subjects, string? parte)
    {
        if (subjects is not { Count: > 0 })
            return null;
        if (!string.IsNullOrWhiteSpace(parte))
        {
            foreach (var s in subjects)
                if (string.Equals(s.Rol, parte, StringComparison.OrdinalIgnoreCase))
                    return s;
        }
        return subjects[0];
    }

    /// <summary>
    /// URL de callback registrada en Kyverum, con nuestro id de correlación incrustado en el path.
    /// Devuelve null si no hay base configurada (Kyverum exige una URL pública; sin ella el create falla).
    /// </summary>
    private string? BuildWebhookUrl(Guid correlationId)
    {
        if (string.IsNullOrWhiteSpace(_options.WebhookCallbackUrl))
            return null;
        return $"{_options.WebhookCallbackUrl.TrimEnd('/')}/{correlationId:D}";
    }

    /// <summary>Lee el cuerpo de error del proveedor (truncado) sin lanzar. Solo para diagnóstico.</summary>
    private static async Task<string> SafeReadBodyAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            return body.Length > 500 ? body[..500] : body;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
        {
            return "(sin cuerpo)";
        }
    }

    // ── Contrato Kyverum (colección Postman "Kyverum Verify") ─────────────────
    private sealed record KyverumCreateValidationBody(
        [property: JsonPropertyName("externalRef")] string ExternalRef,
        [property: JsonPropertyName("metadata")] KyverumMetadata Metadata,
        [property: JsonPropertyName("webhookUrl")] string? WebhookUrl,
        [property: JsonPropertyName("subjects")] IReadOnlyList<KyverumSubject> Subjects);

    private sealed record KyverumMetadata(
        [property: JsonPropertyName("parte")] string? Parte);

    private sealed record KyverumSubject(
        [property: JsonPropertyName("rol")] string Rol,
        [property: JsonPropertyName("nombre")] string Nombre,
        [property: JsonPropertyName("tipoDoc")] string TipoDoc,
        [property: JsonPropertyName("documento")] string Documento,
        // Se omite del JSON si es null (Kyverum lo trata como opcional); presente ⇒ Kyverum notifica al sujeto.
        [property: JsonPropertyName("email"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Email);

    private sealed record KyverumCreateValidationResponse(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("webhookSecret")] string? WebhookSecret,
        // Vencimiento del enlace de captura informado por Kyverum (TTL real del enlace).
        [property: JsonPropertyName("expiresAt")] DateTimeOffset? ExpiresAt,
        [property: JsonPropertyName("captureLinks")] IReadOnlyList<KyverumCaptureLink>? CaptureLinks);

    private sealed record KyverumCaptureLink(
        [property: JsonPropertyName("captureUrl")] string? CaptureUrl);

    // ── Contrato del GET /v1/validations/{id} (reconciliación) ────────────────
    // OJO (Bug #11503): `result` NO es exclusivo del cierre — Kyverum lo reporta (aprobado=false) tras CADA
    // intento fallido, aunque la validación siga abierta con reintentos disponibles. La ÚNICA señal fiable de
    // cierre real es `result.closedAt` (no-null solo cuando la validación CERRÓ: aprobó o agotó reintentos).
    // Los `subjects` top-level reflejan el ÚLTIMO intento (puede ser rechazado aunque la validación no haya
    // cerrado).
    private sealed record KyverumCancelBody([property: JsonPropertyName("motivo")] string Motivo);

    private sealed record KyverumStatusResponse(
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("result")] KyverumStatusResult? Result,
        [property: JsonPropertyName("subjects")] IReadOnlyList<KyverumStatusSubject>? Subjects);

    private sealed record KyverumStatusResult(
        [property: JsonPropertyName("aprobado")] bool? Aprobado,
        // Discriminante de cierre real (ver nota arriba): presente ⇒ la validación CERRÓ en Kyverum.
        [property: JsonPropertyName("closedAt")] string? ClosedAt,
        [property: JsonPropertyName("subjects")] IReadOnlyList<KyverumStatusSubject>? Subjects,
        [property: JsonPropertyName("cancelada")] bool? Cancelada = null,
        [property: JsonPropertyName("reemplazada")] bool? Reemplazada = null);

    private sealed record KyverumStatusSubject(
        [property: JsonPropertyName("rol")] string? Rol,
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("score")] int? Score,
        // Mensaje amigable de Kyverum del ÚLTIMO intento (p.ej. "El rostro no es completamente visible…").
        // NO es PII (no trae datosExtraidos); es la guía que ve el cliente para reintentar mejor.
        [property: JsonPropertyName("motivo")] string? Motivo,
        [property: JsonPropertyName("validadoAt")] string? ValidadoAt,
        // Serie/hash del certificado del subject aprobado (HU #10488). Puede no venir en el GET.
        [property: JsonPropertyName("firmaSerie")] string? FirmaSerie = null,
        // Id del sujeto en Kyverum: lo usa el reenvío (subjects/{subjectId}/reissue).
        [property: JsonPropertyName("id")] string? Id = null,
        // Intentos de captura usados y tope, por persona (contrato de Kyverum). Con ellos se sabe si se agotaron.
        [property: JsonPropertyName("intentos")] int? Intentos = null,
        [property: JsonPropertyName("maxIntentos")] int? MaxIntentos = null);

    // ── Contrato del POST .../subjects/{subjectId}/reissue ────────────────────
    private sealed record KyverumReissueBody(
        [property: JsonPropertyName("enviarCorreo")] bool EnviarCorreo);

    private sealed record KyverumReissueResponse(
        [property: JsonPropertyName("subjectId")] string? SubjectId,
        [property: JsonPropertyName("captureUrl")] string? CaptureUrl,
        [property: JsonPropertyName("enviado")] bool? Enviado,
        [property: JsonPropertyName("tieneEmail")] bool? TieneEmail);
}

/// <summary>Logging source-generated (CA1848) del cliente Kyverum.</summary>
internal static partial class KyverumLog
{
    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Kyverum respondió error HTTP {StatusCode}. Cuerpo: {ErrorBody}")]
    public static partial void ProviderError(ILogger logger, int statusCode, string errorBody);
}
