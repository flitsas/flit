using Flit.Tramites.Application.Identity;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Identity;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>
/// Orden de activación del flujo manual de identidad (HU #13284, Feature #13280, Épica #13202). Común a validaciones de
/// trámite y de prevalidación standalone (<c>ProcedureInstanceId</c> nulo, anclada a su persona); HU #13285 (A3) lo aplica tal cual a
/// mandatarios (fila con <c>MandateSignerId</c>, se conserva) y representante legal: sin rutas propias (las de admin están retiradas, 410). NO lleva tenant: el Super Admin opera sobre cualquier compañía y el tenant sale de LA
/// FILA, así toda escritura y auditoría usa el tenant dueño (el endpoint no confía en <c>X-Tenant-Id</c>).
/// </summary>
public sealed record ActivarIdentidadManualCommand(Guid ValidationId, Guid ActivatedByUserId);

/// <summary>Estado resultante. Sin token: el enlace en claro solo lo recibe <see cref="IManualCaptureLinkNotifier"/>.</summary>
public sealed record ActivarIdentidadManualResult(
    Guid ValidationId,
    Guid TenantId,
    Guid? ProcedureInstanceId,
    string Provider,
    string Status,
    DateTimeOffset ExpiresAt,
    DateTimeOffset ActivatedAt,
    bool KyverumCancelado,
    string Origin,
    bool EmailEnviado);

/// <summary>
/// Activa el flujo manual sobre una validación que NO esté aprobada y vigente. Si la fila está aprobada (vencida) se abre una
/// fila NUEVA para el ciclo manual (Bug #15224); en cualquier otro estado la MISMA fila pasa a proveedor
/// <c>manual</c> / estado <c>manual_activo</c> con un token de 24 h guardado como hash y, además, cifrado (HU #14305: permite copiar el enlace; mismo patrón de hash que el magic-link de
/// la biométrica, <see cref="BiometricToken"/>), cancela la verificación Kyverum en curso y deja auditoría (una fila por paso,
/// sin PII ni secretos ni token). El token en claro se entrega UNA vez al puerto <see cref="IManualCaptureLinkNotifier"/>.
/// <para>Errores: <c>not_found</c> (404), <c>identidad_aprobada_vigente</c> (409), <c>manual_ya_activo</c> (409), <c>tramite_inactivo</c> (409; trámite anulado
/// o revocado, la validación se conserva — Bug #13055).</para>
/// </summary>
public sealed class ActivarIdentidadManualHandler(
    IProcedureInstanceRepository repo,
    IIdentityValidationAuditLog audit,
    IManualCaptureLinkNotifier notifier,
    IManualCaptureTokenProtector tokenProtector,
    TimeProvider? clock = null,
    IBiometricRowLock? rowLock = null,
    IKyverumVerifyClient? kyverum = null,
    IdentityValidationResultApplier? applier = null)
{
    public const string NoEncontrada = "not_found";
    public const string AprobadaVigente = "identidad_aprobada_vigente";
    public const string TramiteInactivo = "tramite_inactivo";
    public const string ManualYaActivo = "manual_ya_activo";
    public const string KyverumYaAprobada = "kyverum_ya_aprobada";
    public const string KyverumNoDisponible = "kyverum_no_disponible";

    /// <summary>Verificación Kyverum con algo en vuelo (o encolado/fallido de envío) que esta activación cancela.</summary>
    private static bool KyverumEnVuelo(ProcedureInstanceBiometricValidation v) =>
        string.Equals(v.Provider, BiometricProviders.Kyverum, StringComparison.Ordinal)
        && v.Status is BiometricEstados.Enviado or BiometricEstados.EnProceso
            or BiometricEstados.PendienteEnvio or BiometricEstados.ErrorEnvio;

    /// <summary>Lo que la activación deja dentro del bloqueo de la fila para que lo use el resto del caso de uso.</summary>
    private sealed record Activacion(
        ProcedureInstanceBiometricValidation? Fila, string? Error, string Token, DateTimeOffset Now,
        string Origen, bool CancelaKyverum, string? KyverumIdPrevio, string EstadoPrevio, string ProveedorPrevio);

    public async Task<(ActivarIdentidadManualResult? Result, string? Error)> HandleAsync(
        ActivarIdentidadManualCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        // Bug #15224 — con otro enlace manual abierto no se toca nada: ni se anula en Kyverum ni se activa.
        var previa = await repo.GetBiometricByIdAsync(command.ValidationId, ct).ConfigureAwait(false);
        if (previa is not null && await HayOtroEnlaceManualAsync(previa, ct).ConfigureAwait(false))
            return (null, ManualYaActivo);

        // Bug #15224 — no pueden quedar dos validaciones vivas: primero se anula en Kyverum y solo entonces se activa la manual.
        var (anulado, errorAnulando) = await AnularEnKyverumAsync(command.ValidationId, ct).ConfigureAwait(false);
        if (errorAnulando is not null)
            return (null, errorAnulando);

        // Bug #15020 — la lectura, la validación y el guardado van bajo el bloqueo de la fila: una recuperación de Kyverum
        // simultánea (que devuelve la fila a Kyverum) no puede pisar ni ser pisada por la activación.
        var a = rowLock is null
            ? await ActivarAsync(command, ct).ConfigureAwait(false)
            : await rowLock.RunLockedAsync(command.ValidationId, c => ActivarAsync(command, c), ct).ConfigureAwait(false);
        if (a.Error is not null || a.Fila is null)
            return (null, a.Error);

        var v = a.Fila;
        var now = a.Now;
        var token = a.Token;
        var origen = a.Origen;
        var cancelaKyverum = a.CancelaKyverum;
        var kyverumIdPrevio = a.KyverumIdPrevio;
        var estadoPrevio = a.EstadoPrevio;
        var proveedorPrevio = a.ProveedorPrevio;

        // Bitácora técnica: una fila por paso. El id de Kyverum queda SOLO aquí (trazabilidad); nunca el token.
        if (cancelaKyverum || anulado)
        {
            await audit.LogAsync(new IdentityValidationAuditEntry(
                IdentityValidationAuditStages.KyverumCanceladoPorManual, IdentityValidationAuditOutcomes.Ok,
                TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
                KyverumVerificationId: kyverumIdPrevio, PartyRole: v.PartyRole,
                Message: "Activación del flujo manual: FLIT deja de tomar la verificación de Kyverum"
                    + (anulado ? " y canceló la validación en Verify." : "."),
                Detail: $"estado_previo={estadoPrevio}; {KyverumIdPrevioResolver.MarcaSoloManual}"), ct).ConfigureAwait(false);
        }

        await audit.LogAsync(new IdentityValidationAuditEntry(
            IdentityValidationAuditStages.ManualActivado, IdentityValidationAuditOutcomes.Ok,
            TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
            KyverumVerificationId: kyverumIdPrevio, PartyRole: v.PartyRole,
            Message: $"Flujo manual activado por el usuario {command.ActivatedByUserId}; enlace de captura vigente "
                + $"{BiometricRules.TokenTtlManualDias} días.",
            Detail: $"origen={origen}; usuario={command.ActivatedByUserId}; estado_previo={estadoPrevio}; proveedor_previo={proveedorPrevio}; "
                + $"kyverum_cancelado={cancelaKyverum}; expira_at={v.ExpiresAt:O}"), ct).ConfigureAwait(false);

        // El token en claro sale de aquí solo hacia el puerto (HU #13287: correo al titular). Si el correo no sale, la activación
        // ya confirmada NO se revierte: se audita 'manual_correo_fallido' y el resultado lo informa (EmailEnviado = false).
        var emailEnviado = await ManualCaptureLinkDelivery.SendAsync(notifier, audit, v, token, ct).ConfigureAwait(false);

        return (new ActivarIdentidadManualResult(
            v.Id, v.TenantId, v.ProcedureInstanceId, v.Provider, v.Status, v.ExpiresAt, now, cancelaKyverum, origen, emailEnviado), null);
    }

    /// <summary>
    /// Anula el enlace de Kyverum antes de activar. Si Kyverum ya la aprobó, aplica la aprobación y NO se activa; si no se puede
    /// confirmar la anulación, tampoco. Una fila aprobada (vencida) no tiene nada que anular.
    /// </summary>
    private async Task<(bool Anulado, string? Error)> AnularEnKyverumAsync(Guid validationId, CancellationToken ct)
    {
        if (kyverum is null)
            return (false, null);

        var v = await repo.GetBiometricByIdAsync(validationId, ct).ConfigureAwait(false);
        var now = (clock ?? TimeProvider.System).GetUtcNow();
        if (v is null || v.CongeladaPorTramite || !v.PuedeActivarFlujoManual(now)
            || !string.Equals(v.Provider, BiometricProviders.Kyverum, StringComparison.Ordinal)
            || !(KyverumEnVuelo(v) || BiometricRules.EsRechazoKyverumConIntentosDisponibles(v))
            || string.IsNullOrWhiteSpace(v.KyverumVerificationId))
            return (false, null); // nada que anular; las reglas de rechazo las decide la activación

        var verificationId = v.KyverumVerificationId;
        try
        {
            var r = await kyverum.AnularEnlaceAsync(verificationId, ct).ConfigureAwait(false);
            if (r.Outcome == KyverumReissueOutcome.Reemitido)
                return (true, null);
            if (r.Outcome == KyverumReissueOutcome.NoExiste)
                return (false, null);
            if (r.Outcome != KyverumReissueOutcome.Aprobada || applier is null)
                return (false, KyverumNoDisponible);

            // El GET va FUERA del bloqueo; la escritura, dentro y sobre la fila releída.
            var status = await kyverum.GetStatusAsync(verificationId, v.PartyRole, ct).ConfigureAwait(false);
            if (status is null)
                return (false, KyverumNoDisponible);
            var aprobada = rowLock is null
                ? await AplicarVeredictoAsync(validationId, verificationId, status, now, ct).ConfigureAwait(false)
                : await rowLock.RunLockedAsync(
                    validationId, c => AplicarVeredictoAsync(validationId, verificationId, status, now, c), ct).ConfigureAwait(false);
            return (false, aprobada ? KyverumYaAprobada : KyverumNoDisponible);
        }
        catch (KyverumVerifyException)
        {
            await audit.LogAsync(new IdentityValidationAuditEntry(
                IdentityValidationAuditStages.KyverumCanceladoPorManual, IdentityValidationAuditOutcomes.Error,
                TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
                KyverumVerificationId: verificationId, PartyRole: v.PartyRole, ErrorType: nameof(KyverumVerifyException),
                Message: "No se pudo anular en Kyverum: el flujo manual no se activa."), ct).ConfigureAwait(false);
            return (false, KyverumNoDisponible);
        }
    }

    /// <summary>
    /// Aplica el resultado que Kyverum ya tenía. <c>true</c> = la fila quedó (o ya estaba) aprobada; <c>false</c> = no se pudo
    /// confirmar, y entonces no se anuncia una aprobación que no ocurrió.
    /// </summary>
    private async Task<bool> AplicarVeredictoAsync(
        Guid validationId, string verificationId, KyverumVerifyStatus status, DateTimeOffset now, CancellationToken ct)
    {
        var v = await repo.GetBiometricByIdAsync(validationId, ct).ConfigureAwait(false);
        if (v is null || !string.Equals(v.Provider, BiometricProviders.Kyverum, StringComparison.Ordinal))
            return false;
        if (v.Status == BiometricEstados.Aprobado)
            return true; // el aviso llegó primero
        if (!await IdentityValidationReconciler.ApplyStatusAsync(applier!, v, status, now, ct).ConfigureAwait(false))
            return false;

        await repo.SaveChangesAsync(ct).ConfigureAwait(false);
        // El veredicto quedó aplicado por consulta: es el hito que ve el historial.
        await audit.LogAsync(new IdentityValidationAuditEntry(
            IdentityValidationAuditStages.Reconcile, v.Status,
            TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
            KyverumVerificationId: verificationId, PartyRole: v.PartyRole,
            Message: "Al activar el flujo manual Kyverum ya había decidido: se aplicó su resultado y no se activó."), ct).ConfigureAwait(false);
        return v.Status == BiometricEstados.Aprobado;
    }

    private async Task<Activacion> ActivarAsync(ActivarIdentidadManualCommand command, CancellationToken ct)
    {
        // Sin filtro de tenant a propósito (ver el comando): la fila trae el tenant dueño y trae el trámite (si hay).
        var v = await repo.GetBiometricByIdAsync(command.ValidationId, ct).ConfigureAwait(false);
        if (v is null)
            return Rechazo(NoEncontrada);

        if (v.CongeladaPorTramite)
            return Rechazo(TramiteInactivo);

        var now = (clock ?? TimeProvider.System).GetUtcNow();
        if (!v.PuedeActivarFlujoManual(now))
            return Rechazo(AprobadaVigente);

        // HU #13285: mandatarios (MandateSignerId) y representante legal se activan igual que el resto; el origen solo se reporta.
        var origen = ManualValidationOrigin.From(v);
        var cancelaKyverum = KyverumEnVuelo(v);
        var kyverumIdPrevio = v.KyverumVerificationId;
        var estadoPrevio = v.Status;
        var proveedorPrevio = v.Provider;

        // Se repite bajo el bloqueo: otra petición pudo abrirlo entre tanto.
        if (await HayOtroEnlaceManualAsync(v, ct).ConfigureAwait(false))
            return Rechazo(ManualYaActivo);

        // Bug #15224 (K-02) — una fila aprobada (aunque vencida) no se muta: el ciclo manual va en una fila nueva.
        if (v.Status == BiometricEstados.Aprobado)
        {
            v = v.NuevoCicloManual(now);
            repo.Add(v);
        }

        var token = BiometricToken.Generate();
        v.ActivarFlujoManual(command.ActivatedByUserId, now, BiometricToken.Hash(token), tokenProtector.Protect(token));
        await repo.SaveChangesAsync(ct).ConfigureAwait(false);

        return new Activacion(v, null, token, now, origen, cancelaKyverum, kyverumIdPrevio, estadoPrevio, proveedorPrevio);
    }

    private async Task<bool> HayOtroEnlaceManualAsync(ProcedureInstanceBiometricValidation v, CancellationToken ct) =>
        await repo.FindFlujoManualAbiertoAsync(v.TenantId, v.DocumentType, v.DocumentNumber, v.MandateSignerId, v.Id, ct)
            .ConfigureAwait(false) is not null;

    private static Activacion Rechazo(string error) =>
        new(null, error, string.Empty, default, string.Empty, false, null, string.Empty, string.Empty);
}
