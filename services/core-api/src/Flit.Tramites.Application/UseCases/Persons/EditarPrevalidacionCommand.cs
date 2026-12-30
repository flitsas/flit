using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.Identity.Events;
using Flit.Tramites.Application.Identity.Rounds;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.Persons;

// ── DTOs ─────────────────────────────────────────────────────────────────────

/// <summary>
/// Entrada para editar una prevalidación standalone — HU #10943 (CF-03, D7). Solo <c>Name</c>/<c>Email</c>
/// (titular) y <c>LegalRepName</c>/<c>LegalRepEmail</c> (representante legal, persona jurídica) son
/// editables. Los campos de documento son OPCIONALES aquí únicamente para detectar un intento de
/// cambiarlos (→ <c>documento_no_editable</c>, 422); nunca se persisten.
/// </summary>
public sealed record EditarPrevalidacionRequest(
    string? Name = null,
    string? Email = null,
    string? LegalRepName = null,
    string? LegalRepEmail = null,
    string? DocumentType = null,
    string? DocumentNumber = null,
    string? LegalRepDocumentType = null,
    string? LegalRepDocumentNumber = null);

/// <summary>
/// Resultado de editar la prevalidación. <see cref="Resent"/> indica si el cambio de correo disparó el
/// reenvío automático (D8); <see cref="CaptureUrl"/> solo viene poblado cuando <see cref="Resent"/> es
/// <c>true</c> y el envío no quedó encolado (proveedor transitorio).
/// <para>Bug #15314 — <see cref="EnlaceManualEnviado"/> solo viene en la validación manual cuando cambió el correo (se emitió un
/// enlace nuevo): <c>true</c> si el correo salió, <c>false</c> si no.</para>
/// </summary>
public sealed record EditarPrevalidacionResult(
    BiometricValidationDto Validation,
    string? CaptureUrl,
    bool Resent,
    bool? EnlaceManualEnviado = null);

/// <summary>Resultado de reenviar manualmente una prevalidación standalone — HU #10943 (CF-03, D8).</summary>
public sealed record ReenviarPrevalidacionResult(
    BiometricValidationDto Validation,
    string CaptureUrl,
    bool Queued = false,
    bool? EnlaceManualEnviado = null);

// ── Servicio compartido de reenvío (mismo registro, mismo token nuevo — D8) ─────

/// <summary>
/// Núcleo del reenvío (D8) compartido por <see cref="EditarPrevalidacionHandler"/> (auto-reenvío al
/// cambiar el correo) y <see cref="ReenviarPrevalidacionHandler"/> (acción manual): opera SIEMPRE sobre
/// el MISMO registro de validación — nuevo token/enlace, <c>ExpiresAt = now + TokenTtlHoras</c>,
/// <c>Attempts</c>/<c>ReconcilePollCount</c> a 0. NO toca <c>ValidUntil</c> (se estampa solo al aprobar).
/// Sin límite de reenvíos ni cooldown entre ellos (el guard D10 de HU #10943 se eliminó a pedido del
/// producto).
/// <para>
/// Tope de rondas (configurador GLOBAL, <see cref="IIdentityRoundsPolicy"/>): un reenvío abre la siguiente RONDA de la misma fila, y el
/// conteo es POR FILA (<c>1 + ResendCount</c>), no por persona ni documento. Con las rondas permitidas agotadas responde
/// <see cref="IdentityRoundsErrors.LimiteRondasAlcanzado"/> ANTES de tocar la fila o el proveedor; la regla vale para los cuatro
/// llamadores (reenvío standalone, edición de correo, reenvío admin y portal). Sin política (tests antiguos) no hay tope.
/// </para>
/// </summary>
internal sealed class PrevalidacionResendService(
    IKyverumVerifyClient kyverum,
    BiometricsProviderOptions providerOptions,
    IWebhookSecretProtector secretProtector,
    IIdentityValidationEventPublisher events,
    IIdentityRoundsPolicy? rounds = null,
    IProcedureInstanceRepository? manuales = null)
{
    /// <summary>HU #13286 — la validación es del flujo manual: no se reenvía a Kyverum (409).</summary>
    internal const string IdentidadManualError = "identidad_manual";

    public async Task<(string? Error, bool Queued, int? CooldownMinutos, string CaptureUrl)> ResendAsync(
        Guid tenantId,
        ProcedureInstanceBiometricValidation validation,
        IdentitySubjectStandalone subject,
        DateTimeOffset now,
        CancellationToken ct)
    {
        // HU #13286 (Épica #13202) — una validación del flujo manual NO se reenvía a Kyverum: hacerlo reescribiría
        // la MISMA fila con un id/secreto de Kyverum y la sacaría del flujo manual. El enlace manual se regenera
        // por su propio caso de uso (activar), no por este núcleo. Este guard cubre los tres llamadores
        // (reenvío standalone, edición de correo y reenvío admin) y corre antes de tocar la fila o el proveedor.
        if (string.Equals(validation.Provider, BiometricProviders.Manual, StringComparison.OrdinalIgnoreCase))
            return (IdentidadManualError, false, null, string.Empty);

        // Bug #15224 — reenviar otra fila de la persona mientras hay un enlace manual abierto dejaría dos enlaces.
        if (manuales is not null && await manuales.FindFlujoManualAbiertoAsync(
                validation.TenantId, validation.DocumentType, validation.DocumentNumber, validation.MandateSignerId,
                validation.Id, ct) is not null)
            return (IdentidadManualError, false, null, string.Empty);

        // Un envío pendiente ya tiene su reenvío en cola: otro encima duplicaría el enlace y el cupo.
        if (validation.Status == BiometricEstados.PendienteEnvio)
            return ("validacion_en_curso", false, null, string.Empty);

        // Tope global de rondas: sin cupo no se crea ni se reemite nada (la fila queda intacta).
        if (rounds is not null && await rounds.IsResendBlockedAsync(validation, ct))
            return (IdentityRoundsErrors.LimiteRondasAlcanzado, false, null, string.Empty);

        return providerOptions.IsKyverum
            ? await ResendKyverumAsync(tenantId, validation, subject, now, ct)
            : ResendMock(tenantId, validation, subject, now);
    }

    private async Task<(string? Error, bool Queued, int? CooldownMinutos, string CaptureUrl)> ResendKyverumAsync(
        Guid tenantId,
        ProcedureInstanceBiometricValidation validation,
        IdentitySubjectStandalone subject,
        DateTimeOffset now,
        CancellationToken ct)
    {
        // Reenvío sobre la MISMA validación de Kyverum (contrato: POST .../subjects/{subjectId}/reissue): el enlace
        // anterior deja de funcionar en el proveedor, no se crea otra validación y el secreto del aviso no cambia.
        // Si el correo cambió, el reissue mandaría el enlace al correo viejo registrado en Kyverum, así que en ese caso
        // se crea una validación nueva. `validation.Email` aún trae el correo anterior: los llamadores lo actualizan después.
        var correoAnterior = validation.Email?.Trim() ?? string.Empty;
        var correoCambio = !string.Equals(correoAnterior, subject.Email.Trim(), StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(validation.KyverumVerificationId) && !correoCambio)
        {
            KyverumReissueResult reissue;
            try
            {
                reissue = await kyverum.ReissueAsync(validation.KyverumVerificationId, ct);
            }
            catch (KyverumVerifyException ex)
            {
                if (!ex.Transient)
                    return ("proveedor_error", false, null, string.Empty);
                return await EncolarReenvioTransitorioAsync(tenantId, validation, now, ct);
            }

            switch (reissue.Outcome)
            {
                case KyverumReissueOutcome.Reemitido:
                    // Mismo registro y misma verificación: solo cambian el enlace, los intentos y el vencimiento (D8).
                    validation.CaptureUrl = reissue.CaptureUrl;
                    validation.Status = BiometricEstados.EnProceso;
                    validation.Attempts = 0;
                    validation.ReconcilePollCount = 0;
                    validation.ExpiresAt = now.AddHours(BiometricRules.TokenTtlHoras);
                    // La ronda cuenta solo si Kyverum confirmó el envío del correo (enviado: true). Si no salió, el enlace
                    // queda vigente para compartirlo por otro canal, pero la ronda no se consume.
                    if (reissue.Enviado)
                        validation.ResendCount += 1;
                    validation.LastResentAt = now;
                    validation.UpdatedAt = now;

                    await events.PublishAsync(new IdentityValidationRequested
                    {
                        TenantId = tenantId,
                        ProcedureInstanceId = validation.ProcedureInstanceId,
                        ValidationId = validation.Id,
                        Provider = BiometricProviders.Kyverum,
                        Parte = ParteDe(validation),
                        ProviderVerificationId = validation.KyverumVerificationId,
                    }, ct);

                    return (null, false, null, reissue.CaptureUrl ?? string.Empty);

                case KyverumReissueOutcome.Aprobada:
                    // Kyverum ya la tiene aprobada: no se reenvía. La reconciliación aplica el aprobado a la fila.
                    return (IdentidadAprobadaEnProveedor, false, null, string.Empty);

                // NoExiste: el proveedor ya no conoce la validación (no hay enlace que invalidar).
                // NoSoportado: Consultas aún sin el RPC de reenvío. Ambos caen a la creación de abajo.
            }
        }

        KyverumVerifyStartResult provider;
        try
        {
            provider = await kyverum.StartVerificationAsync(
                new KyverumVerifyStartRequest(
                    ProcedureInstanceId: validation.ProcedureInstanceId,
                    CorrelationId: validation.Id, // MISMO registro (D8): la webhookUrl no cambia.
                    Parte: ParteDe(validation),
                    Nombre: subject.Nombre,
                    TipoDoc: subject.TipoDocumento,
                    Documento: subject.NumeroDocumento,
                    Email: subject.Email,
                    TenantId: tenantId),
                ct);
        }
        catch (KyverumVerifyException ex)
        {
            if (!ex.Transient)
                return ("proveedor_error", false, null, string.Empty);

            return await EncolarReenvioTransitorioAsync(tenantId, validation, now, ct);
        }

        // Idempotencia con Kyverum (defensa en profundidad, HU #10943): al sobrescribir el secreto del
        // webhook con el de la verificación NUEVA, un webhook tardío de la verificación ANTERIOR (firmado
        // con el secreto viejo) deja de verificar su firma → firma_invalida (401), sin tocar estado ni
        // intentos (ver KyverumWebhookHandler). No requiere cambiar el contrato/mapper de Kyverum.
        validation.KyverumVerificationId = provider.VerificationId;
        validation.CaptureUrl = provider.CaptureUrl;
        validation.WebhookSecretEncrypted = string.IsNullOrEmpty(provider.WebhookSecret)
            ? null
            : secretProtector.Protect(provider.WebhookSecret);
        validation.ProviderStatus = provider.ProviderStatus;
        validation.ProviderPayload = provider.RawPayloadSanitized;
        validation.Status = BiometricEstados.EnProceso;
        validation.Attempts = 0;
        validation.ReconcilePollCount = 0;
        // D8: TTL fijo (BiometricRules.KyverumTokenTtlHoras, 30 días) en el reenvío (no el expiresAt reportado por el proveedor).
        validation.ExpiresAt = now.AddHours(BiometricRules.KyverumTokenTtlHoras);
        validation.ResendCount += 1;
        validation.LastResentAt = now;
        validation.UpdatedAt = now;

        await events.PublishAsync(new IdentityValidationRequested
        {
            TenantId = tenantId,
            ProcedureInstanceId = validation.ProcedureInstanceId,
            ValidationId = validation.Id,
            Provider = BiometricProviders.Kyverum,
            Parte = ParteDe(validation),
            ProviderVerificationId = provider.VerificationId,
        }, ct);

        return (null, false, null, provider.CaptureUrl);
    }

    /// <summary>
    /// Bug #14720 — la parte (rol) solo viaja en validaciones ligadas a un trámite: el webhook y el proveedor la usan para
    /// ubicar al actor. La prevalidación standalone (sin trámite) sigue sin parte, como siempre.
    /// </summary>
    private static string? ParteDe(ProcedureInstanceBiometricValidation validation)
        => validation.ProcedureInstanceId is null ? null : validation.PartyRole;

    /// <summary>Mismo código que <c>AdminReenviarValidacionIdentidadHandler.IdentidadAprobada</c> (responde 409).</summary>
    private const string IdentidadAprobadaEnProveedor = "identidad_aprobada";

    /// <summary>
    /// Falla transitoria (AC11 — HU #10943): encola en pendiente_envio; el worker de envío reintenta. La ronda NO se
    /// cuenta aquí: solo cuenta cuando el worker logra crear el enlace (<c>IdentityValidationSendRetryProcessor</c>), así un
    /// envío que falla no consume cupo. Mientras el envío está pendiente, un nuevo reenvío se rechaza (<c>validacion_en_curso</c>).
    /// </summary>
    private async Task<(string? Error, bool Queued, int? CooldownMinutos, string CaptureUrl)> EncolarReenvioTransitorioAsync(
        Guid tenantId,
        ProcedureInstanceBiometricValidation validation,
        DateTimeOffset now,
        CancellationToken ct)
    {
        validation.Status = BiometricEstados.PendienteEnvio;
        validation.Attempts = 0;
        validation.ReconcilePollCount = 0;
        validation.LastResentAt = now;
        validation.UpdatedAt = now;

        await events.PublishAsync(new IdentityValidationRequested
        {
            TenantId = tenantId,
            ProcedureInstanceId = validation.ProcedureInstanceId,
            ValidationId = validation.Id,
            Provider = BiometricProviders.Kyverum,
            Parte = ParteDe(validation),
        }, ct);

        return (null, true, null, string.Empty);
    }

    private (string? Error, bool Queued, int? CooldownMinutos, string CaptureUrl) ResendMock(
        Guid tenantId,
        ProcedureInstanceBiometricValidation validation,
        IdentitySubjectStandalone subject,
        DateTimeOffset now)
    {
        var token = BiometricToken.Generate();
        validation.TokenHash = BiometricToken.Hash(token);
        validation.Status = BiometricEstados.Enviado;
        validation.Attempts = 0;
        validation.ReconcilePollCount = 0;
        validation.ExpiresAt = now.AddHours(BiometricRules.TokenTtlHoras);
        validation.ResendCount += 1;
        validation.LastResentAt = now;
        validation.UpdatedAt = now;

        // El evento se publica de forma sincrónica (no hay proveedor externo que llamar); mantiene el
        // mismo contrato de eventos que IniciarPrevalidacionHandler.
        events.PublishAsync(new IdentityValidationRequested
        {
            TenantId = tenantId,
            ProcedureInstanceId = validation.ProcedureInstanceId,
            ValidationId = validation.Id,
            Provider = BiometricProviders.Mock,
            Parte = ParteDe(validation),
        }).GetAwaiter().GetResult();

        var captureUrl = $"/api/v1/public/biometric/{token}";
        return (null, false, null, captureUrl);
    }
}

// ── Handler 1: Editar (PATCH) ────────────────────────────────────────────────

/// <summary>
/// Edita los datos de contacto de una prevalidación standalone — HU #10943 (CF-03, D7/D8/D9/D10/D12).
/// Editable ⟺ <c>ProcedureInstanceId IS NULL AND PersonId IS NOT NULL</c> (D12); documento (titular o RL)
/// NUNCA editable (D7); estado <c>aprobado</c> (vigente o vencida) bloquea la edición (D9). Un cambio de
/// correo (titular o RL, comparación case-insensitive/trim) dispara el reenvío automático en la MISMA
/// transacción (D8); editar solo el nombre NO reenvía.
/// <para>Bug #15314 — la validación del flujo manual también se edita: nombre siempre; correo solo si espera captura
/// (<c>manual_activo</c>, o <c>rechazado</c> con motivo: enlace nuevo al correo corregido, sin pasar por el proveedor ni cambiar
/// el estado). En los demás estados manuales un cambio de correo responde
/// <c>identidad_manual</c>.</para>
/// </summary>
public sealed class EditarPrevalidacionHandler(
    IProcedureInstanceRepository repo,
    IKyverumVerifyClient kyverum,
    BiometricsProviderOptions providerOptions,
    IWebhookSecretProtector secretProtector,
    IIdentityValidationEventPublisher events,
    IIdentityValidationAuditLog audit,
    IIdentityRoundsPolicy? rounds = null,
    IManualCaptureLinkNotifier? manualNotifier = null,
    IManualCaptureTokenProtector? manualTokenProtector = null)
{
    private readonly PrevalidacionResendService _resend = new(kyverum, providerOptions, secretProtector, events, rounds, repo);

    public Task<(EditarPrevalidacionResult? Result, string? Error, int? CooldownMinutos)> HandleAsync(
        Guid tenantId,
        Guid validationId,
        EditarPrevalidacionRequest input,
        CancellationToken ct = default) =>
        HandleAsync(tenantId, validationId, input, null, ct);

    /// <summary>Con el usuario de la sesión, que queda como autor del cambio en la bitácora.</summary>
    public async Task<(EditarPrevalidacionResult? Result, string? Error, int? CooldownMinutos)> HandleAsync(
        Guid tenantId,
        Guid validationId,
        EditarPrevalidacionRequest input,
        Guid? requestedByUserId,
        CancellationToken ct)
    {
        var validation = await repo.GetBiometricByIdWithPersonAsync(validationId, tenantId, ct);
        if (validation is null)
            return (null, "not_found", null);

        // D12 — solo standalone. Defensa en profundidad con PersonId (invariante de BD ya lo exige).
        if (validation.ProcedureInstanceId is not null || validation.PersonId is null || validation.Person is null)
            return (null, "no_editable", null);

        // D9 — aprobado (vigente O vencida) bloquea. La vigencia NO importa aquí: el bloqueo es por
        // ESTADO, no por fecha (revalidar exige crear una prevalidación nueva).
        if (validation.Status == BiometricEstados.Aprobado)
            return (null, "identidad_aprobada", null);

        var person = validation.Person;

        // D7 — documento (titular o RL) NUNCA editable. Se valida ANTES de tocar nada (ni persona ni
        // validación cambian, AC6).
        if (HasDocumentChangeAttempt(input, person))
            return (null, "documento_no_editable", null);

        var now = DateTimeOffset.UtcNow;
        var subjectBefore = IniciarPrevalidacionHandler.ResolveSubject(person);
        var emailBefore = subjectBefore.Email.Trim();

        // Calcula los valores PROSPECTIVOS sobre una copia liviana, SIN mutar la entidad `person`
        // rastreada: si el guard de reenvío (D10) bloquea más abajo, ni la persona ni la validación
        // deben quedar con cambios a medias (ni siquiera en memoria).
        var prospective = new Person
        {
            Id = person.Id,
            TenantId = person.TenantId,
            DocumentType = person.DocumentType,
            DocumentNumber = person.DocumentNumber,
            FullName = !string.IsNullOrWhiteSpace(input.Name) ? input.Name.Trim() : person.FullName,
            Email = !string.IsNullOrWhiteSpace(input.Email) ? input.Email.Trim() : person.Email,
            PersonType = person.PersonType,
            LegalRepDocumentType = person.LegalRepDocumentType,
            LegalRepDocumentNumber = person.LegalRepDocumentNumber,
            LegalRepName = person.PersonType == PersonTypes.Juridical && !string.IsNullOrWhiteSpace(input.LegalRepName)
                ? input.LegalRepName.Trim()
                : person.LegalRepName,
            LegalRepEmail = person.PersonType == PersonTypes.Juridical && !string.IsNullOrWhiteSpace(input.LegalRepEmail)
                ? input.LegalRepEmail.Trim()
                : person.LegalRepEmail,
        };

        var subjectAfter = IniciarPrevalidacionHandler.ResolveSubject(prospective);
        var emailAfter = subjectAfter.Email.Trim();
        var emailChanged = !string.Equals(emailBefore, emailAfter, StringComparison.OrdinalIgnoreCase);

        // Bug #15314 — en manual el correo vigente es el de la FILA (a donde salió el enlace), no el de la persona: se compara
        // contra él y, si el request no trae correo, se conserva.
        var esManual = string.Equals(validation.Provider, BiometricProviders.Manual, StringComparison.OrdinalIgnoreCase);
        var nombreAnterior = validation.Name;
        var correoAnterior = validation.Email;
        var traeCorreo = !string.IsNullOrWhiteSpace(input.Email) || !string.IsNullOrWhiteSpace(input.LegalRepEmail);
        if (esManual)
        {
            emailBefore = validation.Email.Trim();
            emailAfter = traeCorreo ? subjectAfter.Email.Trim() : emailBefore;
            emailChanged = !string.Equals(emailBefore, emailAfter, StringComparison.OrdinalIgnoreCase);
        }

        string? captureUrl = null;
        string? tokenManual = null;

        if (emailChanged && esManual)
        {
            if (!ManualContactCorrection.AdmiteCorreoNuevo(validation)
                || manualNotifier is null || manualTokenProtector is null)
                return (null, PrevalidacionResendService.IdentidadManualError, null);

            tokenManual = ManualContactCorrection.RotarEnlace(validation, manualTokenProtector, now);
        }
        else if (emailChanged)
        {
            // D10: el cambio de correo consume cupo igual que un reenvío manual — el guard corre ANTES
            // de aplicar nada (ni a `person` ni a `validation`), así que un bloqueo no deja cambios a medias.
            var (error, _, cooldownMinutos, resendCaptureUrl) =
                await _resend.ResendAsync(tenantId, validation, subjectAfter, now, ct);
            if (error is not null)
                return (null, error, cooldownMinutos);

            captureUrl = string.IsNullOrEmpty(resendCaptureUrl) ? null : resendCaptureUrl;

            // AC13 (Habeas Data) — auditoría del cambio de correo con valores ENMASCARADOS. Nunca en claro.
            await audit.LogAsync(new IdentityValidationAuditEntry(
                IdentityValidationAuditStages.ContactEdited,
                IdentityValidationAuditOutcomes.Ok,
                TenantId: tenantId,
                ValidationId: validation.Id,
                Message: $"Cambio de correo en prevalidación: {MaskEmail(emailBefore)} -> {MaskEmail(emailAfter)}.",
                Detail: $"correo_anterior={MaskEmail(emailBefore)}; correo_nuevo={MaskEmail(emailAfter)}"
                    + AdminReenviarValidacionIdentidadHandler.UsuarioDetail(requestedByUserId)), ct);
        }

        // Guards superados (o sin cambio de correo): ahora sí se aplican los cambios reales.
        person.FullName = prospective.FullName;
        person.Email = prospective.Email;
        person.LegalRepName = prospective.LegalRepName;
        person.LegalRepEmail = prospective.LegalRepEmail;
        person.UpdatedAt = now;

        validation.Name = subjectAfter.Nombre;
        validation.Email = esManual ? emailAfter : subjectAfter.Email;
        validation.UpdatedAt = now;

        // HU #11266 (D12) — el reenvío reutiliza la MISMA fila, pero puede colisionar con OTRA fila en
        // vuelo del mismo (tenant, documento normalizado) — p. ej. una validación de trámite abierta para
        // la misma persona. El resto de handlers que tocan esta bitácora ya atrapan este conflicto
        // (IniciarPrevalidacionCommand.cs, BiometricaCommand.cs, KyverumVerifyCommand.cs); este SaveChanges
        // quedaba sin ese guard.
        try
        {
            await repo.SaveChangesAsync(ct);
        }
        catch (Domain.Identity.IdentityInFlightConflictException)
        {
            return (null, "validacion_en_curso", null);
        }

        // Bug #15314 — la traza y el enlace nuevo salen DESPUÉS de persistir.
        bool? enlaceEnviado = null;
        if (esManual && (emailChanged || !string.Equals(nombreAnterior, validation.Name, StringComparison.Ordinal)))
        {
            await audit.LogAsync(ManualContactCorrection.CambioDeContacto(
                validation, nombreAnterior, correoAnterior, requestedByUserId), ct);
        }

        if (tokenManual is not null)
        {
            enlaceEnviado = await ManualContactCorrection.AuditarYEnviarAsync(
                manualNotifier!, audit, validation, tokenManual, requestedByUserId, ct);
        }

        var dto = IniciarBiometriaHandler.ToDto(validation, now);
        return (new EditarPrevalidacionResult(dto, captureUrl, emailChanged, enlaceEnviado), null, null);
    }

    /// <summary>D7 — ¿el request intenta cambiar el tipo/número de documento (titular o RL)?</summary>
    private static bool HasDocumentChangeAttempt(EditarPrevalidacionRequest input, Person person) =>
        DifferentAndProvided(input.DocumentType, person.DocumentType)
        || DifferentAndProvided(input.DocumentNumber, person.DocumentNumber)
        || DifferentAndProvided(input.LegalRepDocumentType, person.LegalRepDocumentType)
        || DifferentAndProvided(input.LegalRepDocumentNumber, person.LegalRepDocumentNumber);

    private static bool DifferentAndProvided(string? incoming, string? current)
    {
        if (string.IsNullOrWhiteSpace(incoming))
            return false;
        return !string.Equals(incoming.Trim(), (current ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Enmascara un correo para auditoría/Habeas Data (@pii:high): conserva 1-2 caracteres del local-part
    /// y el dominio completo (p.ej. <c>an***@old.com</c>). NUNCA se loguea el correo en claro (AC13).
    /// </summary>
    public static string MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
            return "***";
        var at = email.IndexOf('@');
        if (at <= 0)
            return "***";
        var local = email[..at];
        var domain = email[(at + 1)..];
        var visible = local.Length <= 2 ? local[..1] : local[..2];
        return $"{visible}***@{domain}";
    }
}

// ── Handler 2: Reenviar (POST /resend) ───────────────────────────────────────

/// <summary>
/// Reenvía manualmente la validación de identidad de una prevalidación standalone, sin editar ningún
/// dato — HU #10943 (CF-03, D8/D9/D10/D12). Mismos guards de editabilidad/estado que
/// <see cref="EditarPrevalidacionHandler"/>; el correo destino es el del sujeto VIGENTE (sin cambios).
/// <para>Bug #15314 — sobre una validación manual que espera captura (<c>manual_activo</c>, o <c>rechazado</c> con motivo) emite un enlace de captura nuevo y lo envía al correo
/// de la fila, sin pasar por el proveedor.</para>
/// </summary>
public sealed class ReenviarPrevalidacionHandler(
    IProcedureInstanceRepository repo,
    IKyverumVerifyClient kyverum,
    BiometricsProviderOptions providerOptions,
    IWebhookSecretProtector secretProtector,
    IIdentityValidationEventPublisher events,
    IIdentityValidationAuditLog audit,
    IIdentityRoundsPolicy? rounds = null,
    IManualCaptureLinkNotifier? manualNotifier = null,
    IManualCaptureTokenProtector? manualTokenProtector = null)
{
    private readonly PrevalidacionResendService _resend = new(kyverum, providerOptions, secretProtector, events, rounds, repo);

    /// <summary>
    /// Bug #15279 — mandatario dueño de la validación, si es su validación propia (sin trámite ni persona). Su
    /// reenvío lo hace el mismo servicio de la administración de mandatarios.
    /// </summary>
    public async Task<Guid?> MandatarioDeAsync(Guid tenantId, Guid validationId, CancellationToken ct = default)
    {
        var validation = await repo.GetBiometricByIdWithPersonAsync(validationId, tenantId, ct);
        return validation is { ProcedureInstanceId: null } ? validation.MandateSignerId : null;
    }

    /// <summary>Respuesta del reenvío a partir de la validación que quedó enviada.</summary>
    public async Task<ReenviarPrevalidacionResult?> ResultadoDeAsync(
        Guid tenantId, Guid validationId, bool queued, CancellationToken ct = default)
    {
        var validation = await repo.GetBiometricByIdWithPersonAsync(validationId, tenantId, ct);
        return validation is null
            ? null
            : new ReenviarPrevalidacionResult(
                IniciarBiometriaHandler.ToDto(validation, DateTimeOffset.UtcNow), string.Empty, queued);
    }

    public Task<(ReenviarPrevalidacionResult? Result, string? Error, int? CooldownMinutos)> HandleAsync(
        Guid tenantId,
        Guid validationId,
        CancellationToken ct = default) =>
        HandleAsync(tenantId, validationId, null, ct);

    /// <summary>HU #14937 — con el usuario de la sesión, que queda como autor del reenvío en la bitácora.</summary>
    public async Task<(ReenviarPrevalidacionResult? Result, string? Error, int? CooldownMinutos)> HandleAsync(
        Guid tenantId,
        Guid validationId,
        Guid? requestedByUserId,
        CancellationToken ct)
    {
        var validation = await repo.GetBiometricByIdWithPersonAsync(validationId, tenantId, ct);
        if (validation is null)
            return (null, "not_found", null);

        if (validation.ProcedureInstanceId is not null || validation.PersonId is null || validation.Person is null)
            return (null, "no_editable", null);

        if (validation.Status == BiometricEstados.Aprobado)
            return (null, "identidad_aprobada", null);

        var now = DateTimeOffset.UtcNow;

        if (ManualContactCorrection.AdmiteCorreoNuevo(validation)
            && manualNotifier is not null && manualTokenProtector is not null)
        {
            var token = ManualContactCorrection.RotarEnlace(validation, manualTokenProtector, now);
            await repo.SaveChangesAsync(ct);
            var enviado = await ManualContactCorrection.AuditarYEnviarAsync(
                manualNotifier, audit, validation, token, requestedByUserId, ct);
            return (new ReenviarPrevalidacionResult(
                IniciarBiometriaHandler.ToDto(validation, now), string.Empty, false, enviado), null, null);
        }

        var subject = IniciarPrevalidacionHandler.ResolveSubject(validation.Person);

        var (error, queued, cooldownMinutos, captureUrl) =
            await _resend.ResendAsync(tenantId, validation, subject, now, ct);
        if (error is not null)
            return (null, error, cooldownMinutos);

        validation.Name = subject.Nombre;
        validation.Email = subject.Email;

        // Habeas Data — el reenvío manual también deja traza (stage Resend), con el correo destino
        // ENMASCARADO. Sin esto, POST /resend era la única acción sobre PII sin bitácora.
        await audit.LogAsync(new IdentityValidationAuditEntry(
            IdentityValidationAuditStages.Resend,
            IdentityValidationAuditOutcomes.Ok,
            TenantId: tenantId,
            ValidationId: validation.Id,
            Message: $"Reenvío manual de la prevalidación a {EditarPrevalidacionHandler.MaskEmail(subject.Email)}.",
            Detail: $"correo_destino={EditarPrevalidacionHandler.MaskEmail(subject.Email)}; "
                + $"reenvios_acumulados={validation.ResendCount}; encolado={queued}"
                // HU #14937 — quién reenvió (solo el guid; el nombre se resuelve al leer, solo para Super Admin).
                + (requestedByUserId is { } uid && uid != Guid.Empty ? $"; usuario={uid}" : string.Empty)), ct);

        // Ver comentario equivalente en EditarPrevalidacionHandler.HandleAsync (mismo guard, mismo motivo).
        try
        {
            await repo.SaveChangesAsync(ct);
        }
        catch (Domain.Identity.IdentityInFlightConflictException)
        {
            return (null, "validacion_en_curso", null);
        }

        var dto = IniciarBiometriaHandler.ToDto(validation, now);
        return (new ReenviarPrevalidacionResult(dto, captureUrl, queued), null, null);
    }
}
