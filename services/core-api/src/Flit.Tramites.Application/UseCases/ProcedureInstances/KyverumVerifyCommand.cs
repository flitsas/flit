using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.Identity.Events;
using Flit.Tramites.Application.Identity.Rounds;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using Microsoft.Extensions.Logging;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

// ── DTOs ─────────────────────────────────────────────────────────────────────

/// <summary>
/// Resultado de iniciar una validación Kyverum: la validación + la URL de captura. Si <see cref="Queued"/>
/// es true, el envío falló de forma transitoria y quedó ENCOLADO para reintento (la validación está en
/// <c>pendiente_envio</c> y aún no hay <c>CaptureUrl</c>).
/// </summary>
public sealed record IniciarKyverumVerifyResult(
    BiometricValidationDto Validation, string CaptureUrl, bool Queued = false);

/// <summary>
/// Entrada del webhook de Kyverum: id de NUESTRA validación (de la URL del callback, ya que el cuerpo
/// no lo repite), cuerpo CRUDO (para HMAC) y la firma del header <c>x-kv-signature</c>.
/// </summary>
public sealed record KyverumWebhookInput(Guid ValidationId, byte[] RawBody, string? Signature);

// ── Handler: iniciar validación Kyverum (autenticado) — AC1 ───────────────────

/// <summary>
/// Inicia una validación de identidad con Kyverum (HU #10233, AC1). Mismas precondiciones que el flujo
/// mock (instancia en draft, idempotencia por parte), pero delega la captura al proveedor: llama a
/// <see cref="IKyverumVerifyClient"/>, persiste provider/verification_id/capture_url + el secreto del
/// webhook CIFRADO (Data Protection) + el payload sanitizado, deja la validación en <c>en_proceso</c>
/// y emite el evento <see cref="IdentityValidationRequested"/> (outbox). El token_hash se genera al azar
/// (no se usa magic-link) solo para satisfacer la columna NOT NULL/única. Errores del proveedor →
/// <c>proveedor_no_disponible</c> (transitorio, 503) / <c>proveedor_error</c> (definitivo, 502): AC7.
/// </summary>
public sealed class IniciarKyverumVerifyHandler(
    IProcedureInstanceRepository repo,
    IKyverumVerifyClient kyverum,
    IWebhookSecretProtector secretProtector,
    IIdentityValidationEventPublisher events,
    IIdentityValidationAuditLog audit,
    ISignatureVaultPolicy? vaultPolicy = null,
    IIdentityRoundsPolicy? rondas = null)
{
    private readonly ISignatureVaultPolicy _vaultPolicy = vaultPolicy ?? NullSignatureVaultPolicy.Instance;

    public Task<(IniciarKyverumVerifyResult? Result, string? Error, IdentitySendDecision? Conflict)> HandleAsync(
        Guid id,
        Guid tenantId,
        IniciarBiometriaInput input,
        CancellationToken ct = default) =>
        HandleCoreAsync(id, tenantId, input, permitirRadicadoPendiente: false, requestedBy: null, ct);

    /// <summary>
    /// Épica #14777 — igual que <see cref="HandleAsync(Guid, Guid, IniciarBiometriaInput, CancellationToken)"/>, pero deja en el tracking del
    /// trámite quién (usuario, rol y compañía) pidió la validación (<c>identidad_solicitada</c>).
    /// </summary>
    public Task<(IniciarKyverumVerifyResult? Result, string? Error, IdentitySendDecision? Conflict)> HandleAsync(
        Guid id,
        Guid tenantId,
        IniciarBiometriaInput input,
        IdentityRequestedBy? requestedBy,
        CancellationToken ct = default) =>
        HandleCoreAsync(id, tenantId, input, permitirRadicadoPendiente: false, requestedBy, ct);

    /// <summary>
    /// Bug #13194 (punto 4) — variante del disparo automático (<see cref="EnsureIdentityAndNotifyHandler"/>):
    /// además de los estados editables admite los radicados pendientes de firma
    /// (<see cref="TramiteFirmaPendiente.PermiteIniciarValidacion"/>), para renovar una identidad vencida
    /// antes de la entrega al organismo. El endpoint del gestor sigue usando <see cref="HandleAsync"/>.
    /// </summary>
    public Task<(IniciarKyverumVerifyResult? Result, string? Error, IdentitySendDecision? Conflict)> HandleParaRadicadoPendienteAsync(
        Guid id,
        Guid tenantId,
        IniciarBiometriaInput input,
        CancellationToken ct = default) =>
        HandleCoreAsync(id, tenantId, input, permitirRadicadoPendiente: true, requestedBy: null, ct);

    private async Task<(IniciarKyverumVerifyResult? Result, string? Error, IdentitySendDecision? Conflict)> HandleCoreAsync(
        Guid id,
        Guid tenantId,
        IniciarBiometriaInput input,
        bool permitirRadicadoPendiente,
        IdentityRequestedBy? requestedBy,
        CancellationToken ct)
    {
        var parte = NormalizeParte(input.Parte);
        if (parte is "invalid")
            return (null, "parte_invalida", null);

        // Se cargan también los actores: el wizard dispara la validación enviando SOLO la parte y los
        // datos del sujeto se toman del actor del trámite (fuente única de verdad). Mismo repo que
        // SimularBiometriaHandler.
        var instance = await repo.GetByIdWithBiometricsAndActorsAsync(id, tenantId, ct);
        if (instance is null)
            return (null, "not_found", null);
        // Bug #13194 (punto 4) — el disparo automático (EnsureIdentityAndNotifyHandler) puede renovar una
        // identidad vencida en un trámite radicado que aún no se entrega al organismo para decidir
        // (TramiteFirmaPendiente). El endpoint del gestor conserva la regla de siempre (solo editables).
        var estadoPermitido = permitirRadicadoPendiente
            ? TramiteFirmaPendiente.PermiteIniciarValidacion(instance.Status, instance.SubsanacionActiva)
            : TramiteEstado.PermiteEdicionDatos(instance.Status, instance.SubsanacionActiva);
        if (!estadoPermitido)
            return (null, "not_draft", null);

        // Datos del sujeto ANTES de la precedencia de envío / guard por parte: el body puede
        // sobreescribir; si vienen vacíos, se resuelven desde el SUJETO DE IDENTIDAD (HU #10688).
        //
        // ADR-0053 (Múltiple Propietario) — se resuelve por el documento CRUDO del body (antes de
        // aplicar el fallback al sujeto, que todavía no existe): con 2+ actores del mismo rol, el
        // documento que trae la solicitud es la única forma de saber a cuál copropietario se refiere.
        // Con un documento vacío (legado) o un solo actor en el rol, cae al principal — cero regresión.
        var actoresDelRol = instance.Actors
            .Count(a => string.Equals(a.ActorType, parte, StringComparison.OrdinalIgnoreCase));
        var actor = IdentitySubjectResolver.ActorPorDocumento(instance, parte, input.Documento);
        var subject = actor is null ? null : IdentitySubjectResolver.For(actor);
        var nombre = FirstNonEmpty(input.Nombre, subject?.Nombre);
        var tipoDoc = FirstNonEmpty(input.TipoDoc, subject?.TipoDocumento);
        var documento = FirstNonEmpty(input.Documento, subject?.NumeroDocumento);
        var email = FirstNonEmpty(input.Email, subject?.Email);
        if (nombre is null || tipoDoc is null || documento is null || email is null)
            return (null, actor is null ? "actor_requerido" : "datos_incompletos", null);

        var nowDecision = DateTimeOffset.UtcNow;

        // HU #11265 — precedencia de envío (persona/tenant) PREVIA al guard por parte.
        var decision = await IdentitySendDecisionForTramite.EvaluateAsync(
            repo, _vaultPolicy, tenantId, actor, tipoDoc, documento,
            instance.BiometricValidations.ToList(), nowDecision, ct);
        var (sendError, sendConflict, continueStart) = IdentitySendDecisionForTramite.ToStartOutcome(
            decision, id, parte, instance.BiometricValidations.ToList());
        if (!continueStart)
            return (null, sendError, sendConflict);

        // ADR-0053 (Múltiple Propietario) — idempotencia por parte; con 2+ actores del mismo rol se
        // exige ADEMÁS el documento (ver el mismo cambio y razonamiento en IniciarBiometriaHandler,
        // BiometricaCommand.cs). Sin el filtro, el segundo actor jurídico de un rol recibía
        // `biometria_activa` contra la validación del primero y nunca llegaba a tener la suya propia.
        // Con 1 solo actor por rol NO se exige documento: cero regresión.
        // Bug #15279 — una aprobada vencida por tiempo que el trámite no conserva ya no bloquea la validación nueva.
        var salida = IdentityApprovalResolver.TieneVencidaLocal(instance, nowDecision)
            ? await IdentityApprovalResolver.SalidaDeBorradorAsync(repo, instance, ct)
            : null;
        var existing = instance.BiometricValidations.FirstOrDefault(v =>
            string.Equals(v.PartyRole, parte, StringComparison.OrdinalIgnoreCase)
            && (actoresDelRol <= 1 || BiometricRules.DocumentoCoincide(v, tipoDoc, documento))
            && !BiometricRules.EsAprobadaDeOtraPersona(v, tipoDoc, documento)
            && v.Status is BiometricEstados.Enviado or BiometricEstados.EnProceso
                or BiometricEstados.Aprobado or BiometricEstados.PendienteEnvio
            // HU #13824 — una aprobada que un Super Admin venció a mano ya no bloquea: es justo lo que se revalida.
            && !(v.ExpiredManuallyAt != null && !BiometricRules.EsAprobadaVigente(v, nowDecision))
            && !IdentidadVencidaRevalidacion.YaNoBloquea(v, instance, nowDecision, salida));
        if (existing is not null)
        {
            // Un enlace VENCIDO no debe bloquear el reenvío. Si la validación activa es en_proceso/enviado y
            // su enlace ya expiró (now > ExpiresAt), se terminaliza como `expirado` y se deja crear una nueva
            // (nuevo enlace de captura). Aprobado (ya validó) y pendiente_envio (envío en curso) SÍ bloquean.
            var nowGuard = DateTimeOffset.UtcNow;
            var vencida = existing.Status is BiometricEstados.EnProceso or BiometricEstados.Enviado
                && nowGuard > existing.ExpiresAt;
            if (!vencida)
                return (null, "biometria_activa", null);

            existing.Status = BiometricEstados.Expirado;
            existing.UpdatedAt = nowGuard;
            await repo.SaveChangesAsync(ct);
            await audit.LogAsync(new IdentityValidationAuditEntry(
                IdentityValidationAuditStages.Expired, IdentityValidationAuditOutcomes.Expired,
                TenantId: tenantId, ProcedureInstanceId: id, ValidationId: existing.Id,
                KyverumVerificationId: existing.KyverumVerificationId, PartyRole: parte,
                Message: "Enlace de captura vencido: se expira la validación previa para permitir el reenvío.",
                Detail: $"expires_at={existing.ExpiresAt:O}"), ct);
        }

        // Bug #13885 — ANTES de llamar a Kyverum: cierra las filas en vuelo de trámites anulados, revocados o borrados que
        // impedirían guardar la nueva (índice único por documento) y, si queda una viva, responde 409 sin crear nada en el
        // proveedor. Antes se llamaba a Kyverum, el guardado chocaba con el índice y quedaba una verificación huérfana.
        var bloqueo = await IdentityInFlightRelease.LiberarAsync(
            repo, audit, tenantId, tipoDoc, documento, DateTimeOffset.UtcNow, ct);
        if (bloqueo is not null)
            return (null, "biometria_activa", IdentityInFlightRelease.Conflicto(bloqueo));

        return await EnviarYCrearValidacionAsync(instance, tenantId, parte!, nombre, tipoDoc, documento, email, requestedBy, ct);
    }

    /// <summary>
    /// HU #14627 (Bug #14627, FLIT - SOPORTE) — núcleo de "llamar a Kyverum y crear/encolar la fila",
    /// extraído de <see cref="HandleCoreAsync"/> para que <see cref="AdminReenviarValidacionIdentidadHandler"/>
    /// lo reutilice en el caso "enviar la validación por primera vez" desde el cuadro administrativo (un
    /// actor que nunca tuvo una fila propia). Deliberadamente NO incluye el gate de estado del trámite
    /// (<c>not_draft</c>) ni el guard de "ya existe una activa para esta parte": esos dos los decide cada
    /// llamador (el wizard los tiene arriba en <see cref="HandleCoreAsync"/>; el admin aplica el suyo,
    /// propio, antes de invocar este método). Requiere <paramref name="instance"/> con
    /// <c>BiometricValidations</c> cargada (se le agrega la fila nueva/encolada directamente).
    /// </summary>
    internal async Task<(IniciarKyverumVerifyResult? Result, string? Error, IdentitySendDecision? Conflict)> EnviarYCrearValidacionAsync(
        ProcedureInstance instance,
        Guid tenantId,
        string parte,
        string nombre,
        string tipoDoc,
        string documento,
        string email,
        IdentityRequestedBy? requestedBy,
        CancellationToken ct)
    {
        var id = instance.Id;

        // Rondas por PERSONA en la empresa: una fila nueva también consume ronda (no solo el reenvío).
        if (rondas is not null && await rondas.IsPersonBlockedAsync(tenantId, tipoDoc, documento, ct))
            return (null, IdentityRoundsErrors.LimiteRondasAlcanzado, null);

        // Id de NUESTRA validación: se genera ANTES de llamar al proveedor para incrustarlo en la
        // webhookUrl (el webhook de Kyverum no repite el id en el cuerpo → correlación por URL).
        var validationId = Guid.NewGuid();

        await audit.LogAsync(new IdentityValidationAuditEntry(
            IdentityValidationAuditStages.Send, IdentityValidationAuditOutcomes.Ok,
            TenantId: tenantId, ProcedureInstanceId: id, ValidationId: validationId, PartyRole: parte,
            Message: "Enviando validación a Kyverum (create)."), ct);

        // Llamada al proveedor. NUNCA propaga la API key ni el secreto en el mensaje de error (AC7).
        KyverumVerifyStartResult provider;
        try
        {
            provider = await kyverum.StartVerificationAsync(
                new KyverumVerifyStartRequest(id, validationId, parte, nombre, tipoDoc, documento, email, tenantId),
                ct);
        }
        catch (KyverumVerifyException ex)
        {
            await audit.LogAsync(new IdentityValidationAuditEntry(
                IdentityValidationAuditStages.SendError, IdentityValidationAuditOutcomes.Error,
                TenantId: tenantId, ProcedureInstanceId: id, ValidationId: validationId, PartyRole: parte,
                ErrorType: nameof(KyverumVerifyException), HttpStatus: ex.Transient ? 503 : 502,
                Message: ex.Transient ? "Create falló (transitorio): se encola para reintento." : "Create rechazado (definitivo)."), ct);

            // Fallo DEFINITIVO (datos/4xx): no se reintenta.
            if (!ex.Transient)
                return (null, "proveedor_error", null);

            // Fallo TRANSITORIO (proveedor caído/timeout/5xx): se ENCOLA para reintento. Persiste la
            // validación en pendiente_envio con los datos del sujeto; el worker (provider-agnostic)
            // reintentará el envío sin intervención del gestor y la pasará a en_proceso al lograrlo.
            var queuedAt = DateTimeOffset.UtcNow;
            var queued = new ProcedureInstanceBiometricValidation
            {
                Id = validationId,
                TenantId = tenantId,
                ProcedureInstanceId = id,
                PartyRole = parte,
                Name = nombre,
                DocumentType = tipoDoc,
                DocumentNumber = documento,
                Email = email,
                RegisteredEmail = email,
                Status = BiometricEstados.PendienteEnvio,
                TokenHash = BiometricToken.Hash(BiometricToken.Generate()),
                ExpiresAt = queuedAt.AddHours(BiometricRules.KyverumTokenTtlHoras),
                Attempts = 1, // el primer intento (síncrono) ya falló
                MaxAttempts = BiometricRules.KyverumMaxIntentos,
                CreatedAt = queuedAt,
                Provider = BiometricProviders.Kyverum,
            };
            await IdentityRoundsCupo.AplicarAlCrearAsync(rondas, queued, ct);
            instance.BiometricValidations.Add(queued);
            repo.Add(queued);
            // Épica #14777 — quién pidió la validación (también cuando queda encolada para reintento).
            await IdentidadSolicitadaEvento.RegistrarAsync(repo, tenantId, id, parte, requestedBy, queuedAt, ct);
            try
            {
                await repo.SaveChangesAsync(ct);
            }
            catch (Domain.Identity.IdentityInFlightConflictException)
            {
                return (null, "biometria_activa",
                    IdentitySendDecisionForTramite.InFlightRaceConflict(IdentitySendOrigen.Tramite));
            }

            var queuedDto = IniciarBiometriaHandler.ToDto(queued, queuedAt);
            return (new IniciarKyverumVerifyResult(queuedDto, string.Empty, Queued: true), null, null);
        }

        var now = DateTimeOffset.UtcNow;
        var validation = new ProcedureInstanceBiometricValidation
        {
            Id = validationId,
            TenantId = tenantId,
            ProcedureInstanceId = id,
            PartyRole = parte,
            Name = nombre,
            DocumentType = tipoDoc,
            DocumentNumber = documento,
            Email = email,
            RegisteredEmail = email,
            Status = BiometricEstados.EnProceso,
            // Sin magic-link en Kyverum: token_hash aleatorio para cumplir NOT NULL/único.
            TokenHash = BiometricToken.Hash(BiometricToken.Generate()),
            // Vencimiento REAL del enlace de captura (Kyverum lo informa en `expiresAt`). Si el proveedor no
            // lo envía, se cae al TTL local por defecto. Es lo que decide cuándo el enlace queda inservible y
            // el gestor debe pedir uno nuevo (Expired del DTO + terminalización del worker).
            ExpiresAt = provider.ExpiresAt ?? now.AddHours(BiometricRules.KyverumTokenTtlHoras),
            Attempts = 0,
            MaxAttempts = BiometricRules.KyverumMaxIntentos,
            CreatedAt = now,
            Provider = BiometricProviders.Kyverum,
            KyverumVerificationId = provider.VerificationId,
            CaptureUrl = provider.CaptureUrl,
            // Secreto del webhook (por-tenant, dashboard). Si no está configurado se deja null y el
            // webhook fallará cerrado (401) hasta configurarlo.
            WebhookSecretEncrypted = string.IsNullOrEmpty(provider.WebhookSecret)
                ? null
                : secretProtector.Protect(provider.WebhookSecret),
            ProviderStatus = provider.ProviderStatus,
            ProviderPayload = provider.RawPayloadSanitized,
        };
        await IdentityRoundsCupo.AplicarAlCrearAsync(rondas, validation, ct);

        instance.BiometricValidations.Add(validation);
        repo.Add(validation);
        // Épica #14777 — quién pidió la validación, en el mismo guardado.
        await IdentidadSolicitadaEvento.RegistrarAsync(repo, tenantId, id, parte, requestedBy, now, ct);

        await events.PublishAsync(new IdentityValidationRequested
        {
            TenantId = tenantId,
            ProcedureInstanceId = id,
            ValidationId = validation.Id,
            Provider = BiometricProviders.Kyverum,
            Parte = parte,
            ProviderVerificationId = provider.VerificationId,
        }, ct);

        try
        {
            await repo.SaveChangesAsync(ct);
        }
        catch (Domain.Identity.IdentityInFlightConflictException)
        {
            return (null, "biometria_activa",
                IdentitySendDecisionForTramite.InFlightRaceConflict(IdentitySendOrigen.Tramite));
        }

        await audit.LogAsync(new IdentityValidationAuditEntry(
            IdentityValidationAuditStages.SendResponse, IdentityValidationAuditOutcomes.Ok,
            TenantId: tenantId, ProcedureInstanceId: id, ValidationId: validation.Id,
            KyverumVerificationId: provider.VerificationId, PartyRole: parte,
            SecretPresent: validation.WebhookSecretEncrypted is not null, ProviderStatus: provider.ProviderStatus,
            Message: "Create OK: validación en_proceso, captura enviada."), ct);

        var dto = IniciarBiometriaHandler.ToDto(validation, now);
        return (new IniciarKyverumVerifyResult(dto, provider.CaptureUrl), null, null);
    }

    // Parte vacía → comprador (matrícula, única parte), igual que SimularBiometriaHandler: así la
    // validación queda con Parte="comprador" y el gate del wizard (BiometriaAprobada) la reconoce.
    private static string? NormalizeParte(string? parte)
    {
        var p = string.IsNullOrWhiteSpace(parte)
            ? BiometricRules.ParteComprador
            : parte.Trim().ToLowerInvariant();
        return p is BiometricRules.ParteComprador or BiometricRules.ParteVendedor ? p : "invalid";
    }

    /// <summary>Primer valor no vacío (recortado), o null si ambos están vacíos.</summary>
    private static string? FirstNonEmpty(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) ? a.Trim()
        : !string.IsNullOrWhiteSpace(b) ? b!.Trim()
        : null;
}

// ── Handler: webhook Kyverum (público) — AC2/AC3 ──────────────────────────────

/// <summary>
/// Procesa el webhook de Kyverum (HU #10233, AC2/AC3). Resuelve la validación por NUESTRO id (que viaja
/// en la URL del callback — el cuerpo no lo repite) y verifica la firma HMAC-SHA256
/// (<c>x-kv-signature: sha256=&lt;hex&gt;</c>) sobre el cuerpo CRUDO. Con firma válida confía en el cuerpo y
/// aplica el resultado. Firma presente y NO válida ⇒ <c>firma_invalida</c> (401) sin tocar la BD (AC3).
/// <para><b>Robustez (keyring):</b> si el secreto NO se puede descifrar (<see cref="CryptographicException"/>
/// del keyring de Data Protection) o está ausente, NUNCA devuelve 500 ni confía en el cuerpo: consulta el
/// estado real a Kyverum (autenticado con API key) y aplica ese resultado. Así el webhook SIGUE funcionando
/// y auto-cura la validación aunque el keyring esté roto entre réplicas/reinicios.</para>
/// Idempotente: estados terminales devuelven <c>ok</c> sin re-aplicar. Persiste provider_status/payload
/// SANITIZADO (sin OCR/PII) y emite <see cref="IdentityValidationCompleted"/> (outbox).
/// </summary>
public sealed class KyverumWebhookHandler(
    IProcedureInstanceRepository repo,
    IWebhookSecretProtector secretProtector,
    IKyverumVerifyClient kyverum,
    IdentityValidationResultApplier applier,
    IIdentityValidationAuditLog audit,
    ILogger<KyverumWebhookHandler> logger,
    IIdentityRoundsPolicy? rondas = null,
    IIdentityActorNotifier? actorMail = null,
    IBiometricRowLock? rowLock = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Bug #15224 — el aviso lee y escribe la fila bajo su bloqueo: si se cruza con la activación del flujo manual, uno de los dos
    /// espera y vuelve a leer. Sin esto el aviso guardaba sobre una copia vieja y dejaba la fila manual aprobada y sin firma.
    /// </summary>
    private Task<(string? Result, string? Error)> BajoBloqueoAsync(
        Guid validationId, Func<CancellationToken, Task<(string? Result, string? Error)>> accion, CancellationToken ct) =>
        rowLock is null ? accion(ct) : rowLock.RunLockedAsync(validationId, accion, ct);

    public Task<(string? Result, string? Error)> HandleAsync(KyverumWebhookInput input, CancellationToken ct = default) =>
        BajoBloqueoAsync(input.ValidationId, c => ProcesarDirectoAsync(input, c), ct);

    private async Task<(string? Result, string? Error)> ProcesarDirectoAsync(KyverumWebhookInput input, CancellationToken ct)
    {
        var signaturePresent = !string.IsNullOrWhiteSpace(input.Signature);

        if (input.RawBody is null || input.RawBody.Length == 0)
        {
            await audit.LogAsync(new IdentityValidationAuditEntry(
                IdentityValidationAuditStages.WebhookReceived, "cuerpo_invalido",
                ValidationId: input.ValidationId, SignaturePresent: signaturePresent, HttpStatus: 400), ct);
            return (null, "cuerpo_invalido");
        }

        // Correlación por NUESTRO id (de la URL). No se confía en el cuerpo para localizar la validación.
        var v = await repo.GetBiometricByIdAsync(input.ValidationId, ct);
        if (v is null)
        {
            await audit.LogAsync(new IdentityValidationAuditEntry(
                IdentityValidationAuditStages.WebhookReceived, IdentityValidationAuditOutcomes.NotFound,
                ValidationId: input.ValidationId, SignaturePresent: signaturePresent, HttpStatus: 404), ct);
            return (null, "not_found");
        }

        var secretPresent = !string.IsNullOrWhiteSpace(v.WebhookSecretEncrypted);

        // LLEGADA del webhook: queda registrada SIEMPRE (con firma/secreto presentes).
        await audit.LogAsync(new IdentityValidationAuditEntry(
            IdentityValidationAuditStages.WebhookReceived, IdentityValidationAuditOutcomes.Received,
            TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
            KyverumVerificationId: v.KyverumVerificationId, PartyRole: v.PartyRole,
            SignaturePresent: signaturePresent, SecretPresent: secretPresent), ct);

        // Bug #13055 — trámite anulado o revocado: el veredicto del proveedor no se aplica (ni conteo de
        // intentos, ni rechazo por agotamiento, ni consulta de respaldo). Se responde 200 para que
        // Kyverum no reintente, y la auditoría deja constancia de que el proveedor sí respondió.
        // Bug #13885 — si la fila seguía en vuelo, se cierra como expirada para que no bloquee a la persona.
        if (v.CongeladaPorTramite)
        {
            await audit.LogAsync(new IdentityValidationAuditEntry(
                IdentityValidationAuditStages.WebhookReceived, IdentityValidationAuditOutcomes.TramiteInactivo,
                TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
                KyverumVerificationId: v.KyverumVerificationId, PartyRole: v.PartyRole,
                SignaturePresent: signaturePresent, SecretPresent: secretPresent, HttpStatus: 200,
                Message: $"Trámite {v.ProcedureInstance!.Status}: el resultado del proveedor no se aplica."), ct);
            await CerrarSiEnVueloAsync(v, ct);
            return ("ok", null);
        }

        // HU #13286 (Épica #13202) — la validación ya es del flujo manual (A2 limpió id, url y secreto de Kyverum):
        // un webhook tardío NO la decide. 200 para que Kyverum no reintente; no se verifica firma, no se
        // consulta al proveedor, no se aplica nada y no se persiste. La bitácora no lleva payload ni secretos.
        // Bug #15020 — si el flujo manual aún espera la captura (manual_activo), el aviso puede ser la aprobación de la verificación
        // que se canceló: se consulta a Kyverum (GET autoritativo, nunca el cuerpo) y, si está aprobada, se recupera. En cualquier
        // otro estado manual el aviso se ignora.
        if (string.Equals(v.Provider, BiometricProviders.Manual, StringComparison.OrdinalIgnoreCase))
            return await ManejarFilaManualAsync(v, signaturePresent, httpStatus: 200, ct);

        // Descifrado del secreto (vía rápida HMAC). CryptographicException (keyring/ApplicationName) ⇒ NO 500.
        string? secret = null;
        string? decryptError = null;
        if (secretPresent)
        {
            try
            {
                secret = secretProtector.Unprotect(v.WebhookSecretEncrypted!);
            }
            catch (CryptographicException ex)
            {
                decryptError = ex.GetType().Name;
            }
        }

        if (secret is null)
        {
            // No verificable (secreto ausente o indescifrable) → auditar el diagnóstico y reconciliar por consulta.
            await audit.LogAsync(new IdentityValidationAuditEntry(
                IdentityValidationAuditStages.WebhookNotVerifiable,
                secretPresent ? IdentityValidationAuditOutcomes.DecryptFailed : IdentityValidationAuditOutcomes.SecretMissing,
                TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
                KyverumVerificationId: v.KyverumVerificationId, PartyRole: v.PartyRole,
                SignaturePresent: signaturePresent, SecretPresent: secretPresent,
                DecryptOk: secretPresent ? false : null, ErrorType: decryptError,
                Message: secretPresent
                    ? "El secreto no se pudo descifrar (keyring/ApplicationName no coincide); se reconcilia por consulta."
                    : "La validación no tiene secreto de webhook; se reconcilia por consulta."), ct);
            WebhookLog.SecretNotVerifiable(logger, v.Id);
            return await ReconcileFromKyverumAsync(v, ct);
        }

        // Firma presente y verificable: si NO valida ⇒ 401 (seguridad, AC3).
        if (!KyverumWebhookVerifier.IsValid(input.RawBody, input.Signature, secret))
        {
            await audit.LogAsync(new IdentityValidationAuditEntry(
                IdentityValidationAuditStages.WebhookSignatureInvalid, IdentityValidationAuditOutcomes.SignatureInvalid,
                TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
                KyverumVerificationId: v.KyverumVerificationId, PartyRole: v.PartyRole,
                SignaturePresent: signaturePresent, SecretPresent: true, DecryptOk: true, HttpStatus: 401), ct);
            return (null, "firma_invalida");
        }

        if (await TryRegistrarSolicitudRevisionAsync(v, input.RawBody, ct))
            return ("ok", null);

        // La persona pidió reintentar el registro desde la pantalla de captura (validation.reopened).
        if (await TryReabrirAsync(v, input.RawBody, ct))
            return ("ok", null);

        // Idempotencia: estados terminales no se re-procesan (AC2), salvo el rechazo aplicado antes de agotar los
        // intentos: un aprobado posterior del mismo enlace lo reemplaza (el applier decide).
        if ((v.Status is BiometricEstados.Aprobado or BiometricEstados.Rechazado)
            && !BiometricRules.EsRechazoKyverumConIntentosDisponibles(v))
            return ("ok", null);

        return await ApplyFromBodyAsync(v, input.RawBody, ct);
    }

    /// <summary>
    /// HU #13351 (ADR-0065 §6) — aviso de Kyverum que llegó a Consultas, ya verificado contra el secreto que guarda
    /// Consultas, y que llega aquí por el bus. Mismo tratamiento que <see cref="HandleAsync"/> después de la firma:
    /// trámite congelado, estados terminales idempotentes, conteo de intentos y aplicación del resultado.
    /// </summary>
    public Task<(string? Result, string? Error)> HandleVerifiedAsync(Guid validationId, byte[] rawBody, CancellationToken ct = default) =>
        BajoBloqueoAsync(validationId, c => ProcesarVerificadoAsync(validationId, rawBody, c), ct);

    private async Task<(string? Result, string? Error)> ProcesarVerificadoAsync(Guid validationId, byte[] rawBody, CancellationToken ct)
    {
        if (rawBody is null || rawBody.Length == 0)
            return (null, "cuerpo_invalido");

        var v = await repo.GetBiometricByIdAsync(validationId, ct);
        if (v is null)
        {
            await audit.LogAsync(new IdentityValidationAuditEntry(
                IdentityValidationAuditStages.WebhookReceived, IdentityValidationAuditOutcomes.NotFound,
                ValidationId: validationId, Message: "Aviso verificado por Consultas para una validación que no existe."), ct);
            return (null, "not_found");
        }

        await audit.LogAsync(new IdentityValidationAuditEntry(
            IdentityValidationAuditStages.WebhookReceived, IdentityValidationAuditOutcomes.Received,
            TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
            KyverumVerificationId: v.KyverumVerificationId, PartyRole: v.PartyRole,
            SignaturePresent: true, Message: "Aviso recibido por Consultas (firma verificada allí) y entregado por el bus."), ct);

        if (v.CongeladaPorTramite)
        {
            await audit.LogAsync(new IdentityValidationAuditEntry(
                IdentityValidationAuditStages.WebhookReceived, IdentityValidationAuditOutcomes.TramiteInactivo,
                TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
                KyverumVerificationId: v.KyverumVerificationId, PartyRole: v.PartyRole,
                Message: $"Trámite {v.ProcedureInstance!.Status}: el resultado del proveedor no se aplica."), ct);
            await CerrarSiEnVueloAsync(v, ct);
            return ("ok", null);
        }

        // Bug #15020 — aviso sobre una fila del flujo manual: NUNCA se aplica el cuerpo (aprobaba la fila manual sin firma, sin
        // certificado y sin carta). Con manual_activo se recupera consultando a Kyverum; en otro estado se ignora.
        if (string.Equals(v.Provider, BiometricProviders.Manual, StringComparison.OrdinalIgnoreCase))
            return await ManejarFilaManualAsync(v, signaturePresent: true, httpStatus: null, ct);

        if (await TryRegistrarSolicitudRevisionAsync(v, rawBody, ct))
            return ("ok", null);

        if (await TryReabrirAsync(v, rawBody, ct))
            return ("ok", null);

        if (v.Status is BiometricEstados.Aprobado or BiometricEstados.Rechazado)
            return ("ok", null);

        return await ApplyFromBodyAsync(v, rawBody, ct);
    }

    /// <summary>
    /// Aviso de Kyverum sobre una validación que ya es del flujo manual: se ignora. Bug #15224 (regla del PO 22/12/2026): al
    /// activar la manual el enlace de Kyverum se anula allá, así que no quedan dos validaciones vivas.
    /// </summary>
    private async Task<(string? Result, string? Error)> ManejarFilaManualAsync(
        ProcedureInstanceBiometricValidation v, bool signaturePresent, int? httpStatus, CancellationToken ct)
    {
        await audit.LogAsync(new IdentityValidationAuditEntry(
            IdentityValidationAuditStages.WebhookIgnoradoManual, IdentityValidationAuditOutcomes.Ok,
            TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
            PartyRole: v.PartyRole, SignaturePresent: signaturePresent, HttpStatus: httpStatus,
            Message: "Webhook de Kyverum ignorado: la validación está en el flujo manual."), ct);
        return ("ok", null);
    }

    /// <summary>Evento de Kyverum Verify cuando la persona, tras agotar los intentos, pulsa «Reintentar registro».</summary>
    public const string EventoReabierta = "validation.reopened";

    /// <summary>
    /// Aviso <c>validation.reopened</c> (pedido del PO 18/11/2026): la persona agotó los intentos, Verify le
    /// dio intentos nuevos en el MISMO enlace y el soporte no tiene que reenviarlo. Si esta validación de
    /// Kyverum quedó rechazada por agotar los intentos, vuelve a <c>en_proceso</c> con el conteo en cero y la
    /// vigencia renovada, para que el resultado de los intentos nuevos se aplique como el de cualquier intento.
    /// Devuelve <c>true</c> si el aviso era de reapertura (aplicado o no); <c>false</c> para cualquier otro evento.
    /// </summary>
    public const string EventoSolicitudRevision = "validation.review_requested";

    /// <summary>
    /// Bug #15224 — aviso <c>validation.review_requested</c> (guía Verify 29/10/2026): la persona agotó sus intentos y pide una
    /// nueva validación. No cambia el estado ni cuenta como intento; queda en el historial para que la empresa decida si
    /// reenvía el enlace (los intentos son el freno contra la suplantación: nunca se reenvía solo por este aviso).
    /// </summary>
    private async Task<bool> TryRegistrarSolicitudRevisionAsync(ProcedureInstanceBiometricValidation v, byte[] rawBody, CancellationToken ct)
    {
        string? requestId, detalle;
        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Texto(root, "evento") != EventoSolicitudRevision)
                return false;
            requestId = Texto(root, "requestId");
            detalle = root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object
                && data.TryGetProperty("subject", out var s) && s.ValueKind == JsonValueKind.Object
                    ? $"intentos={Numero(s, "intentos")}/{Numero(s, "maxIntentos")}; score_facial={Numero(s, "scoreFacial")}; motivo={Texto(s, "motivo")?.Replace(';', ',')}"
                    : null;
        }
        catch (JsonException)
        {
            return false;
        }

        var aplica = string.Equals(v.KyverumVerificationId, requestId, StringComparison.OrdinalIgnoreCase);
        await audit.LogAsync(new IdentityValidationAuditEntry(
            IdentityValidationAuditStages.WebhookReceived, IdentityValidationAuditOutcomes.Ok,
            TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
            KyverumVerificationId: v.KyverumVerificationId, PartyRole: v.PartyRole,
            SecretPresent: true, DecryptOk: true, ProviderStatus: aplica ? EventoSolicitudRevision : null, HttpStatus: 200,
            Message: aplica
                ? "La persona agotó sus intentos y pidió una nueva validación: falta decidir si se le reenvía el enlace."
                : "Solicitud de revisión de una verificación que ya no es la vigente: sin efecto.",
            Detail: detalle), ct);
        return true;

        static string? Texto(JsonElement e, string nombre) =>
            e.TryGetProperty(nombre, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
        static string Numero(JsonElement e, string nombre) =>
            e.TryGetProperty(nombre, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetRawText() : "-";
    }

    private async Task<bool> TryReabrirAsync(ProcedureInstanceBiometricValidation v, byte[] rawBody, CancellationToken ct)
    {
        KyverumWebhookPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<KyverumWebhookPayload>(rawBody, JsonOptions);
        }
        catch (JsonException)
        {
            return false;
        }

        if (!string.Equals(payload?.Evento, EventoReabierta, StringComparison.Ordinal))
            return false;

        var aplica = string.Equals(v.Provider, BiometricProviders.Kyverum, StringComparison.OrdinalIgnoreCase)
            && v.Status == BiometricEstados.Rechazado
            && v.RejectionReasonCode is null
            && !string.IsNullOrWhiteSpace(v.KyverumVerificationId)
            && string.Equals(v.KyverumVerificationId, payload!.RequestId, StringComparison.OrdinalIgnoreCase);
        if (!aplica)
        {
            await audit.LogAsync(new IdentityValidationAuditEntry(
                IdentityValidationAuditStages.WebhookReceived, IdentityValidationAuditOutcomes.Ok,
                TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
                KyverumVerificationId: v.KyverumVerificationId, PartyRole: v.PartyRole,
                SecretPresent: true, DecryptOk: true, ProviderStatus: EventoReabierta, HttpStatus: 200,
                Message: $"Reapertura de Kyverum sin efecto: la validación está en {v.Status}."), ct);
            return true;
        }

        var now = DateTimeOffset.UtcNow;

        // La reapertura cuenta como ronda: si la persona ya no tiene rondas, no se reabre y el rechazo queda final.
        if (rondas is not null && await rondas.IsResendBlockedAsync(v, ct))
        {
            await audit.LogAsync(new IdentityValidationAuditEntry(
                IdentityValidationAuditStages.RoundExhausted, IdentityValidationAuditOutcomes.Rejected,
                TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
                KyverumVerificationId: v.KyverumVerificationId, PartyRole: v.PartyRole, ProviderStatus: EventoReabierta,
                Message: "Reapertura pedida por la persona, pero no tiene rondas disponibles: el rechazo queda final."), ct);
            return true;
        }

        v.Status = BiometricEstados.EnProceso;
        v.Attempts = 0;
        v.ReconcilePollCount = 0;
        v.ExpiresAt = now.AddHours(BiometricRules.KyverumTokenTtlHoras);
        v.ResendCount += 1;
        v.LastResentAt = now;
        v.UpdatedAt = now;
        try
        {
            await repo.SaveChangesAsync(ct);
        }
        catch (Domain.Identity.IdentityInFlightConflictException)
        {
            // Ya hay otra validación en vuelo para el mismo documento: esa es la vigente.
            await repo.ReloadBiometricAsync(v, ct);
            await audit.LogAsync(new IdentityValidationAuditEntry(
                IdentityValidationAuditStages.WebhookReceived, IdentityValidationAuditOutcomes.Ok,
                TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
                KyverumVerificationId: v.KyverumVerificationId, PartyRole: v.PartyRole,
                SecretPresent: true, DecryptOk: true, ProviderStatus: EventoReabierta, HttpStatus: 200,
                Message: "Reapertura de Kyverum sin efecto: hay otra validación en vuelo para el mismo documento."), ct);
            return true;
        }

        await audit.LogAsync(new IdentityValidationAuditEntry(
            IdentityValidationAuditStages.WebhookApplied, BiometricEstados.EnProceso,
            TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
            KyverumVerificationId: v.KyverumVerificationId, PartyRole: v.PartyRole,
            SecretPresent: true, DecryptOk: true, ProviderStatus: EventoReabierta, HttpStatus: 200,
            Message: "La persona pidió reintentar el registro: intentos en cero y vigencia renovada."), ct);
        // Bug #14720 — el botón de Kyverum reabre el mismo enlace y no manda correo. FLIT sí se lo envía al titular.
        if (actorMail is not null && !string.IsNullOrWhiteSpace(v.CaptureUrl))
            await actorMail.NotifyAsync(new IdentityActorNotice(v.Id, v.TenantId, v.Email, v.Name, v.CaptureUrl), ct);
        return true;
    }

    /// <summary>
    /// Bug #13885 — una validación en vuelo de un trámite anulado o revocado se cierra como <c>expirado</c> al recibir el
    /// aviso: no se aplica el veredicto (Bug #13055 se respeta), solo se libera el documento. Si ya era terminal no cambia.
    /// </summary>
    private async Task CerrarSiEnVueloAsync(ProcedureInstanceBiometricValidation v, CancellationToken ct)
    {
        if (!BiometricRules.EsEnVueloDeTramiteInactivo(v))
            return;

        var estadoPrevio = v.Status;
        v.Status = BiometricEstados.Expirado;
        v.UpdatedAt = DateTimeOffset.UtcNow;
        await repo.SaveChangesAsync(ct);
        await audit.LogAsync(
            IdentityInFlightRelease.CierreAuditado(v, estadoPrevio, "Aviso de Kyverum sobre un trámite inactivo"), ct);
    }

    /// <summary>Vía rápida: firma válida ⇒ confiar en el cuerpo del webhook y aplicar.</summary>
    private async Task<(string? Result, string? Error)> ApplyFromBodyAsync(
        ProcedureInstanceBiometricValidation v, byte[] rawBody, CancellationToken ct)
    {
        KyverumWebhookPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<KyverumWebhookPayload>(rawBody, JsonOptions);
        }
        catch (JsonException)
        {
            return (null, "cuerpo_invalido");
        }

        if (payload is null)
            return (null, "cuerpo_invalido");

        // Bug #14720 — un aviso de aprobado se aplica en esta entrega, sin GET de respaldo.
        // Cubre `data.aprobado` y el evento `validation.approved` aunque el cuerpo no traiga `data`.
        if (EsAvisoAprobado(payload))
            return await AplicarAprobadoDesdeAvisoAsync(v, payload, ct);

        // Bug #15224 — `validation.expired` no es un intento: no se cuenta. El estado se confirma consultando a Kyverum.
        if (string.Equals(payload.Evento, "validation.expired", StringComparison.OrdinalIgnoreCase))
            return await ReconcileFromKyverumAsync(v, ct);

        if (payload.Data is null)
            return (null, "cuerpo_invalido");

        // Kyverum emite `validation.rejected` en CADA intento fallido aunque queden reintentos: un rechazo del
        // webhook NO es terminal por sí solo. El CONTEO de intentos es autoritativo aquí (un webhook = un intento),
        // deduplicando por una clave estable del cuerpo inmutable para que un redelivery del MISMO evento no
        // recuente; el worker/poll de reconciliación ya NO cuenta (así se elimina el doble-conteo webhook+poll que
        // inflaba los intentos). Con intentos aún disponibles la validación queda `en_proceso` (el cliente reintenta
        // en el móvil); solo se marca rechazado al agotar los intentos.
        if (!payload.Data.Aprobado)
        {
            // Clave del intento tomada del cuerpo INMUTABLE (closedAt del intento ?? ts del evento ?? requestId):
            // estable entre redeliveries del mismo evento y distinta entre intentos. Se recorta a la longitud
            // de la columna. `attempt_key` se registra en la bitácora (Detail) para poder auditar el dedup.
            var attemptKey = Truncate(FirstNonEmpty(payload.Data.ClosedAt, payload.Ts, payload.RequestId), 40);

            if (attemptKey is null)
            {
                // Cuerpo sin ninguna clave para deduplicar (caso patológico): NO se cuenta por webhook, para no
                // arriesgar un doble-conteo no deduplicable. Se reconcilia (sin contar) y el worker acompaña.
                await audit.LogAsync(new IdentityValidationAuditEntry(
                    IdentityValidationAuditStages.WebhookReceived, IdentityValidationAuditOutcomes.Pending,
                    TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
                    KyverumVerificationId: v.KyverumVerificationId, PartyRole: v.PartyRole,
                    SecretPresent: true, DecryptOk: true, ProviderStatus: payload.Evento, HttpStatus: 200,
                    Message: "Webhook de intento rechazado sin clave en el cuerpo: no se cuenta (se reconcilia).",
                    Detail: "attempt_key=<null>"), ct);
                return await ReconcileFromKyverumAsync(v, ct);
            }

            // Conteo ATÓMICO e idempotente: un único UPDATE con guarda `last_attempt_at <> @key`. Dos entregas
            // paralelas del MISMO intento cuentan una sola vez (la fila se bloquea y la 2ª no cumple la guarda);
            // esto blinda la ventana de doble-entrega del webhook que se observó en DEV.
            var counted = await repo.TryCountKyverumAttemptAsync(v.Id, attemptKey, DateTimeOffset.UtcNow, ct);
            if (!counted)
            {
                // Redelivery del mismo intento (o la validación ya no está en_proceso): no se recuenta.
                await audit.LogAsync(new IdentityValidationAuditEntry(
                    IdentityValidationAuditStages.WebhookReceived, IdentityValidationAuditOutcomes.Pending,
                    TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
                    KyverumVerificationId: v.KyverumVerificationId, PartyRole: v.PartyRole,
                    SecretPresent: true, DecryptOk: true, ProviderStatus: payload.Evento, HttpStatus: 200,
                    Message: "Webhook de intento rechazado ya contado (redelivery): no se recuenta.",
                    Detail: $"attempt_key={attemptKey}"), ct);
                // Si un ciclo anterior contó el último intento pero falló al reconciliar (GET Kyverum caído),
                // la fila puede quedar en_proceso con Attempts >= MaxAttempts. Reintentamos terminalizar.
                await repo.ReloadBiometricAsync(v, ct);
                if (await TryTerminalizeExhaustedAttemptsAsync(v, payload, ct))
                    return ("ok", null);
                return ("ok", null);
            }

            // El UPDATE atómico ya persistió el conteo + reinició el presupuesto de sondeo del worker. Se recarga
            // la entidad rastreada para ver el nuevo conteo antes de enriquecer/terminalizar.
            await repo.ReloadBiometricAsync(v, ct);

            await audit.LogAsync(new IdentityValidationAuditEntry(
                IdentityValidationAuditStages.WebhookReceived, IdentityValidationAuditOutcomes.Pending,
                TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
                KyverumVerificationId: v.KyverumVerificationId, PartyRole: v.PartyRole,
                SecretPresent: true, DecryptOk: true, ProviderStatus: payload.Evento, HttpStatus: 200,
                Message: $"Webhook de intento rechazado contado ({v.Attempts}/{v.MaxAttempts}). Se reconcilia contra el resultado.",
                Detail: $"attempt_key={attemptKey}; conteo={v.Attempts}/{v.MaxAttempts}{MotivoDetail(IniciarBiometriaHandler.ExtractUltimoIntentoMotivo(v))}"), ct);

            // Terminalización DETERMINISTA al agotar intentos: no depende de que GetStatusAsync devuelva
            // `rechazado_intento` (si Kyverum ya cerró o el GET falla, antes quedaba en_proceso para siempre).
            if (await TryTerminalizeExhaustedAttemptsAsync(v, payload, ct))
                return ("ok", null);

            // Aún quedan intentos → enriquecer motivo del último intento vía GET (sin volver a contar).
            return await ReconcileFromKyverumAsync(v, ct);
        }

        return (null, "cuerpo_invalido");
    }

    /// <summary>Aprobado en el cuerpo del aviso: se aplica ya, aunque un GET de respaldo fuera a fallar.</summary>
    private async Task<(string? Result, string? Error)> AplicarAprobadoDesdeAvisoAsync(
        ProcedureInstanceBiometricValidation v, KyverumWebhookPayload payload, CancellationToken ct)
    {
        var subject = SelectSubject(payload.Data?.Subjects, v.PartyRole);
        await applier.ApplyAsync(
            v,
            new IdentityValidationTerminalResult(
                true, payload.Evento, Sanitize(payload, subject), subject?.Score, subject?.FirmaSerie),
            DateTimeOffset.UtcNow,
            ct);

        await repo.SaveChangesAsync(ct);

        await audit.LogAsync(new IdentityValidationAuditEntry(
            IdentityValidationAuditStages.WebhookApplied, v.Status,
            TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
            KyverumVerificationId: v.KyverumVerificationId, PartyRole: v.PartyRole,
            SecretPresent: true, DecryptOk: true, ProviderStatus: payload.Evento, HttpStatus: 200,
            Message: "Resultado aplicado desde el aviso (aprobado), sin consulta de respaldo."), ct);
        return ("ok", null);
    }

    /// <summary><c>data.aprobado</c> o el evento <c>validation.approved</c> (aunque falte <c>data</c>).</summary>
    private static bool EsAvisoAprobado(KyverumWebhookPayload payload) =>
        payload.Data?.Aprobado == true
        || string.Equals(payload.Evento, "validation.approved", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Si el conteo de intentos ya agotó <see cref="ProcedureInstanceBiometricValidation.MaxAttempts"/>,
    /// aplica rechazo terminal inmediatamente (sin depender de GetStatusAsync). Evita prevalidaciones/
    /// trámites colgados en <c>en_proceso</c> tras fallar los N intentos de Kyverum cuando el GET falla
    /// o ya no reporta <c>rechazado_intento</c>.
    /// </summary>
    private async Task<bool> TryTerminalizeExhaustedAttemptsAsync(
        ProcedureInstanceBiometricValidation v, KyverumWebhookPayload payload, CancellationToken ct)
    {
        if (v.Status is BiometricEstados.Aprobado or BiometricEstados.Rechazado or BiometricEstados.Expirado)
            return false;
        if (v.MaxAttempts <= 0 || v.Attempts < v.MaxAttempts)
            return false;

        var subject = SelectSubject(payload.Data?.Subjects, v.PartyRole);
        var now = DateTimeOffset.UtcNow;
        await applier.ApplyAsync(
            v,
            new IdentityValidationTerminalResult(
                false, payload.Evento, Sanitize(payload, subject), subject?.Score),
            now,
            ct);
        await repo.SaveChangesAsync(ct);

        await audit.LogAsync(new IdentityValidationAuditEntry(
            IdentityValidationAuditStages.WebhookApplied, BiometricEstados.Rechazado,
            TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
            KyverumVerificationId: v.KyverumVerificationId, PartyRole: v.PartyRole,
            SecretPresent: true, DecryptOk: true, ProviderStatus: payload.Evento, HttpStatus: 200,
            Message: $"Intentos agotados ({v.Attempts}/{v.MaxAttempts}): rechazo terminal aplicado desde el webhook.",
            Detail: $"attempt_key={Truncate(FirstNonEmpty(payload.Data?.ClosedAt, payload.Ts, payload.RequestId), 40) ?? "<null>"}{MotivoDetail(IniciarBiometriaHandler.ExtractMotivoRechazo(v))}"), ct);
        return true;
    }

    /// <summary>
    /// Respaldo cuando no se puede verificar la firma: consulta el estado real a Kyverum (autenticado con el
    /// API key, no depende del keyring) y lo aplica. Devuelve <c>reintentar</c> ante fallo transitorio del
    /// proveedor (→ 503, Kyverum reintenta el webhook).
    /// </summary>
    private async Task<(string? Result, string? Error)> ReconcileFromKyverumAsync(
        ProcedureInstanceBiometricValidation v, CancellationToken ct)
    {
        if ((v.Status is BiometricEstados.Aprobado or BiometricEstados.Rechazado)
            && !BiometricRules.EsRechazoKyverumConIntentosDisponibles(v))
            return ("ok", null);
        if (string.IsNullOrWhiteSpace(v.KyverumVerificationId))
            return ("ok", null); // sin id no hay cómo consultar; el worker/reintento lo cubrirá.

        KyverumVerifyStatus? status;
        try
        {
            status = await kyverum.GetStatusAsync(v.KyverumVerificationId, v.PartyRole, ct);
        }
        catch (KyverumVerifyException ex)
        {
            await audit.LogAsync(new IdentityValidationAuditEntry(
                IdentityValidationAuditStages.Reconcile, IdentityValidationAuditOutcomes.Error,
                TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
                KyverumVerificationId: v.KyverumVerificationId, PartyRole: v.PartyRole,
                ErrorType: nameof(KyverumVerifyException), HttpStatus: ex.Transient ? 503 : 502,
                Message: "Falló la consulta de estado durante el respaldo del webhook."), ct);
            return (null, ex.Transient ? "reintentar" : "no_verificable");
        }

        if (status is null)
            return ("ok", null);

        // El reconciliador cuenta los intentos (rechazado_intento) y persiste conteo/motivo o terminaliza al
        // agotar; devuelve si cambió algo. Se guarda cuando cambió (aprobado/rechazado/en_proceso con intento).
        var applied = await IdentityValidationReconciler.ApplyStatusAsync(applier, v, status, DateTimeOffset.UtcNow, ct);
        if (applied)
            await repo.SaveChangesAsync(ct);

        await audit.LogAsync(new IdentityValidationAuditEntry(
            IdentityValidationAuditStages.Reconcile,
            applied ? v.Status : IdentityValidationAuditOutcomes.Pending,
            TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
            KyverumVerificationId: v.KyverumVerificationId, PartyRole: v.PartyRole,
            ProviderStatus: status.Status,
            Message: applied
                ? $"Respaldo del webhook: sincronizado (estado: {v.Status}; intentos {v.Attempts}/{v.MaxAttempts})."
                : "Respaldo del webhook: Kyverum aún no resuelve (sigue en proceso).",
            Detail: $"validado_at={status.AttemptAt ?? "<null>"}"
                + MotivoDetail(IniciarBiometriaHandler.ExtractUltimoIntentoMotivo(v) ?? IniciarBiometriaHandler.ExtractMotivoRechazo(v))), ct);
        return ("ok", null);
    }

    /// <summary>
    /// HU #14937 (Feature #14936) — fragmento <c>; motivo=&lt;texto&gt;</c> del Detail de la bitácora para que la lectura muestre el
    /// motivo de un rechazo de Kyverum. El texto ya es sanitizado (sin PII); se quitan <c>;</c> y comillas para no romper el formato
    /// clave=valor. Vacío si no hay motivo.
    /// </summary>
    private static string MotivoDetail(string? motivo)
    {
        if (string.IsNullOrWhiteSpace(motivo))
            return string.Empty;
        var limpio = motivo.Replace(';', ',').Replace('"', '\'').Trim();
        return $"; motivo={Truncate(limpio, 300)}";
    }

    /// <summary>Primer valor no vacío (recortado), o null si todos están vacíos.</summary>
    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var v in values)
            if (!string.IsNullOrWhiteSpace(v))
                return v.Trim();
        return null;
    }

    /// <summary>Recorta a <paramref name="max"/> caracteres (para respetar el largo de la columna). Null-safe.</summary>
    private static string? Truncate(string? value, int max) =>
        value is null || value.Length <= max ? value : value[..max];

    /// <summary>Sujeto de la parte (match por rol, case-insensitive); si no, el primero del arreglo.</summary>
    private static KyverumWebhookSubject? SelectSubject(IReadOnlyList<KyverumWebhookSubject>? subjects, string? parte)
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
    /// Payload sanitizado para trazabilidad: ids del evento, veredicto, score, sello de firma y
    /// coincidencias (booleans). NUNCA incluye <c>datosExtraidos</c> (OCR: nombres/fecha/sexo = PII cruda).
    /// </summary>
    private static string Sanitize(KyverumWebhookPayload payload, KyverumWebhookSubject? subject) =>
        JsonSerializer.Serialize(new
        {
            evento = payload.Evento,
            request_id = payload.RequestId,
            delivery_id = payload.DeliveryId,
            aprobado = payload.Data?.Aprobado,
            status = subject?.Status,
            score = subject?.Score,
            firma_serie = subject?.FirmaSerie,
            coincidencias = subject?.Coincidencias,
            proveedor = BiometricProviders.Kyverum,
        });
}

// ── Contrato del webhook Kyverum (CONTRATO-API.md). datosExtraidos se omite a propósito (PII OCR). ──
public sealed record KyverumWebhookPayload(
    [property: JsonPropertyName("evento")] string? Evento,
    [property: JsonPropertyName("requestId")] string? RequestId,
    [property: JsonPropertyName("data")] KyverumWebhookData? Data,
    [property: JsonPropertyName("deliveryId")] string? DeliveryId,
    [property: JsonPropertyName("ts")] string? Ts);

public sealed record KyverumWebhookData(
    [property: JsonPropertyName("aprobado")] bool Aprobado,
    [property: JsonPropertyName("closedAt")] string? ClosedAt,
    [property: JsonPropertyName("subjects")] IReadOnlyList<KyverumWebhookSubject>? Subjects);

public sealed record KyverumWebhookSubject(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("rol")] string? Rol,
    [property: JsonPropertyName("documento")] string? Documento,
    [property: JsonPropertyName("status")] string? Status,
    [property: JsonPropertyName("score")] int? Score,
    [property: JsonPropertyName("firmaSerie")] string? FirmaSerie,
    [property: JsonPropertyName("coincidencias")] KyverumCoincidencias? Coincidencias);

public sealed record KyverumCoincidencias(
    [property: JsonPropertyName("documento")] bool Documento,
    [property: JsonPropertyName("nombre")] bool Nombre);

/// <summary>Logging source-generated (CA1848) del webhook. NUNCA incluye el secreto ni PII.</summary>
internal static partial class WebhookLog
{
    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Webhook Kyverum {ValidationId}: firma no verificable (secreto ausente o keyring no puede descifrar); se reconcilia por consulta autenticada.")]
    public static partial void SecretNotVerifiable(ILogger logger, Guid validationId);
}
