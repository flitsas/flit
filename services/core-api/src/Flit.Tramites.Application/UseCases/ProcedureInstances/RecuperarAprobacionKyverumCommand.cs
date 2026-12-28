using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.Identity.Events;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>
/// Bug #15020 — pide recuperar la aprobación de la verificación Kyverum que canceló el flujo manual. <paramref name="RequestedByUserId"/>
/// es el Super Admin que pulsó «Actualizar desde Kyverum»; <c>null</c> = recuperación automática (aviso tardío de Kyverum). NO lleva
/// tenant: el Super Admin opera sobre cualquier compañía y el tenant sale de LA FILA.
/// </summary>
public sealed record RecuperarAprobacionKyverumCommand(Guid ValidationId, Guid? RequestedByUserId = null);

/// <summary>Resultado de la recuperación. <see cref="Resultado"/>: <c>aprobada</c> | <c>sin_cambios</c>.</summary>
public sealed record RecuperarAprobacionKyverumResult(
    string Resultado, string KyverumStatus, string Status, string Provider, Guid TenantId, Guid? ProcedureInstanceId);

/// <summary>
/// Bug #15020 — resuelve el id de la verificación Kyverum que canceló la activación manual: la columna
/// <c>kyverum_verification_id_previous</c> o, en filas anteriores a ella, el de la última auditoría <c>kyverum_cancelado_por_manual</c>.
/// </summary>
public static class KyverumIdPrevioResolver
{
    public static async Task<string?> ResolveAsync(
        IProcedureInstanceRepository repo, ProcedureInstanceBiometricValidation v, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(v);

        if (!string.IsNullOrWhiteSpace(v.KyverumVerificationIdPrevious))
            return v.KyverumVerificationIdPrevious.Trim();

        var auditoria = await repo.ListIdentityAuditByValidationAsync(v.Id, ct).ConfigureAwait(false);
        return auditoria
            .Where(e => e.Stage == IdentityValidationAuditStages.KyverumCanceladoPorManual
                && !string.IsNullOrWhiteSpace(e.KyverumVerificationId))
            .OrderByDescending(e => e.OccurredAt)
            .Select(e => e.KyverumVerificationId!.Trim())
            .FirstOrDefault();
    }

    /// <summary>Marca en la auditoría de las activaciones con la regla «solo queda la manual» (Bug #15224).</summary>
    public const string MarcaSoloManual = "regla=solo_manual";

    /// <summary>
    /// ¿La fila pasó a manual ya con la regla nueva? Entonces no se recupera la aprobación de Kyverum: «Actualizar desde Kyverum»
    /// queda solo para reparar las activaciones anteriores.
    /// </summary>
    public static async Task<bool> EsSoloManualAsync(
        IProcedureInstanceRepository repo, ProcedureInstanceBiometricValidation v, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(v);
        var auditoria = await repo.ListIdentityAuditByValidationAsync(v.Id, ct).ConfigureAwait(false);
        return auditoria?.Any(e => e.Stage == IdentityValidationAuditStages.KyverumCanceladoPorManual
            && e.Detail?.Contains(MarcaSoloManual, StringComparison.Ordinal) == true) == true;
    }

    /// <summary>¿El estado de la fila permite la recuperación (sin mirar el trámite ni el id)?</summary>
    public static bool EstadoPermite(ProcedureInstanceBiometricValidation v) =>
        v.EvaluarRecuperacionKyverum() is RecuperacionKyverumElegibilidad.Elegible or RecuperacionKyverumElegibilidad.ElegibleMezclada;
}

/// <summary>
/// Bug #15020 — recupera la aprobación de Kyverum de una validación que pasó al flujo manual. Pasaba así: el Super Admin activaba el
/// flujo manual (limpia el id de Kyverum) y, segundos después, llegaba el aviso «aprobado» de la verificación cancelada; la persona
/// SÍ había completado la captura remota. Ahora el id se conserva (<c>KyverumVerificationIdPrevious</c>) y este caso de uso:
/// <list type="number">
/// <item>solo procede con el flujo manual SIN decisión humana (<c>manual_activo</c>, o la fila «mezclada» que dejó el incidente:
/// proveedor manual, aprobada sin revisión); nunca con captura en revisión ni aprobada/rechazada por revisión manual;</item>
/// <item>consulta el estado REAL a Kyverum (<c>GET</c> autenticado; no confía en cuerpos de webhook);</item>
/// <item>si está aprobada, devuelve la fila a Kyverum y aplica la aprobación por el mismo camino de siempre
/// (<see cref="IdentityValidationResultApplier"/>: estado, vigencia y evento → outbox → firma, carta y FUR). En la fila «mezclada» ya
/// aprobada reencola el evento de la outbox;</item>
/// <item>lo hace bajo el bloqueo de la fila (<see cref="IBiometricRowLock"/>) para no pisarse con una activación manual simultánea.</item>
/// </list>
/// Errores: <c>not_found</c>, <c>sin_verificacion_kyverum</c>, <c>captura_manual_en_revision</c>, <c>aprobada_manual</c>,
/// <c>tramite_inactivo</c>, <c>no_aplica</c> (409) y <c>kyverum_no_disponible</c> (502).
/// </summary>
public sealed class RecuperarAprobacionKyverumHandler(
    IProcedureInstanceRepository repo,
    IKyverumVerifyClient kyverum,
    IdentityValidationResultApplier applier,
    IIdentityValidationEventPublisher events,
    IIdentityValidationAuditLog audit,
    IBiometricRowLock? rowLock = null,
    TimeProvider? clock = null)
{
    public const string NoEncontrada = "not_found";
    public const string SinVerificacionKyverum = "sin_verificacion_kyverum";
    public const string CapturaManualEnRevision = "captura_manual_en_revision";
    public const string AprobadaManual = "aprobada_manual";
    public const string TramiteInactivo = "tramite_inactivo";
    public const string NoAplica = "no_aplica";
    public const string KyverumNoDisponible = "kyverum_no_disponible";

    public const string ResultadoAprobada = "aprobada";
    public const string ResultadoSinCambios = "sin_cambios";

    public async Task<(RecuperarAprobacionKyverumResult? Result, string? Error)> HandleAsync(
        RecuperarAprobacionKyverumCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var v = await repo.GetBiometricByIdAsync(command.ValidationId, ct).ConfigureAwait(false);
        if (v is null)
            return (null, NoEncontrada);

        var error = Validar(v);
        if (error is not null)
            return (null, error);

        var verificationId = await KyverumIdPrevioResolver.ResolveAsync(repo, v, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(verificationId))
            return (null, SinVerificacionKyverum);

        // Una fila «mezclada» (manual, aprobada y sin revisión) siempre se puede reparar.
        if (v.EvaluarRecuperacionKyverum() != RecuperacionKyverumElegibilidad.ElegibleMezclada
            && await KyverumIdPrevioResolver.EsSoloManualAsync(repo, v, ct).ConfigureAwait(false))
            return (null, NoAplica);

        // Consulta autoritativa FUERA del bloqueo (no se sostiene una transacción durante una llamada HTTP).
        KyverumVerifyStatus? status;
        try
        {
            status = await kyverum.GetStatusAsync(verificationId, v.PartyRole, ct).ConfigureAwait(false);
        }
        catch (KyverumVerifyException)
        {
            await audit.LogAsync(new IdentityValidationAuditEntry(
                IdentityValidationAuditStages.Reconcile, IdentityValidationAuditOutcomes.Error,
                TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
                KyverumVerificationId: verificationId, PartyRole: v.PartyRole, ErrorType: nameof(KyverumVerifyException),
                Message: "Recuperación de Kyverum: falló la consulta de estado."), ct).ConfigureAwait(false);
            return (null, KyverumNoDisponible);
        }

        if (status is null)
            return (null, SinVerificacionKyverum); // Kyverum no conoce esa verificación (404).

        var aprobada = string.Equals((status.Status ?? string.Empty).Trim(), "aprobado", StringComparison.OrdinalIgnoreCase);
        if (!aprobada)
        {
            await audit.LogAsync(new IdentityValidationAuditEntry(
                IdentityValidationAuditStages.Reconcile, IdentityValidationAuditOutcomes.Pending,
                TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
                KyverumVerificationId: verificationId, PartyRole: v.PartyRole, ProviderStatus: status.Status,
                Message: "Recuperación de Kyverum: la verificación cancelada aún no está aprobada; no se cambia nada."), ct)
                .ConfigureAwait(false);
            return (new RecuperarAprobacionKyverumResult(
                ResultadoSinCambios, status.Status ?? string.Empty, v.Status, v.Provider, v.TenantId, v.ProcedureInstanceId), null);
        }

        var tenantId = v.TenantId;
        var instanceId = v.ProcedureInstanceId;
        var partyRole = v.PartyRole;
        var validationId = v.Id;

        var (aplicado, errorAplicando, estadoPrevio, mezclada, estadoFinal, providerFinal) = rowLock is null
            ? await AplicarAsync(validationId, verificationId, status, command, ct).ConfigureAwait(false)
            : await rowLock.RunLockedAsync(
                validationId, c => AplicarAsync(validationId, verificationId, status, command, c), ct).ConfigureAwait(false);
        if (!aplicado)
            return (null, errorAplicando);

        await audit.LogAsync(new IdentityValidationAuditEntry(
            IdentityValidationAuditStages.KyverumRecuperado, IdentityValidationAuditOutcomes.Approved,
            TenantId: tenantId, ProcedureInstanceId: instanceId, ValidationId: validationId,
            KyverumVerificationId: verificationId, PartyRole: partyRole, ProviderStatus: status.Status,
            Message: "Se recuperó la aprobación de Kyverum: la persona había completado la verificación antes de activarse el flujo manual.",
            Detail: command.RequestedByUserId is { } u
                ? $"origen=usuario; usuario={u}; estado_previo={estadoPrevio}; mezclada={mezclada}"
                : $"origen=automatico; estado_previo={estadoPrevio}; mezclada={mezclada}"), ct).ConfigureAwait(false);

        return (new RecuperarAprobacionKyverumResult(
            ResultadoAprobada, status.Status ?? string.Empty, estadoFinal, providerFinal, tenantId, instanceId), null);
    }

    /// <summary>Mapea la elegibilidad de la fila (y el trámite) al código de error; <c>null</c> = se puede continuar.</summary>
    private static string? Validar(ProcedureInstanceBiometricValidation v)
    {
        if (v.CongeladaPorTramite)
            return TramiteInactivo;

        return v.EvaluarRecuperacionKyverum() switch
        {
            RecuperacionKyverumElegibilidad.Elegible or RecuperacionKyverumElegibilidad.ElegibleMezclada => null,
            RecuperacionKyverumElegibilidad.CapturaEnRevision => CapturaManualEnRevision,
            RecuperacionKyverumElegibilidad.AprobadaManual => AprobadaManual,
            _ => NoAplica,
        };
    }

    /// <summary>
    /// Bajo el bloqueo de la fila: vuelve a leerla, re-verifica que sigue siendo elegible (otra operación pudo cambiarla entre la
    /// consulta a Kyverum y el bloqueo) y aplica la aprobación.
    /// </summary>
    private async Task<(bool Aplicado, string? Error, string EstadoPrevio, bool Mezclada, string Estado, string Provider)> AplicarAsync(
        Guid validationId,
        string verificationId,
        KyverumVerifyStatus status,
        RecuperarAprobacionKyverumCommand command,
        CancellationToken ct)
    {
        var v = await repo.GetBiometricByIdAsync(validationId, ct).ConfigureAwait(false);
        if (v is null)
            return (false, NoEncontrada, string.Empty, false, string.Empty, string.Empty);

        var error = Validar(v);
        if (error is not null)
            return (false, error, v.Status, false, v.Status, v.Provider);

        var now = (clock ?? TimeProvider.System).GetUtcNow();
        var estadoPrevio = v.Status;
        var mezclada = v.EvaluarRecuperacionKyverum() == RecuperacionKyverumElegibilidad.ElegibleMezclada;

        v.RestaurarVerificacionKyverum(verificationId, now, BiometricToken.Hash(BiometricToken.Generate()));

        // Misma lógica de aprobación de siempre (estado, vigencia, evento 'completed' en la outbox). En la fila «mezclada» (ya
        // aprobada) el aplicador es idempotente y no re-emite: el evento ya existente se reencola abajo.
        await applier.ApplyAsync(
            v,
            new IdentityValidationTerminalResult(true, status.Status, status.RawPayloadSanitized, status.Score, status.FirmaSerie),
            now,
            ct).ConfigureAwait(false);

        if (!string.Equals(v.Status, BiometricEstados.Aprobado, StringComparison.Ordinal))
            return (false, NoAplica, estadoPrevio, mezclada, v.Status, v.Provider);

        await repo.SaveChangesAsync(ct).ConfigureAwait(false);

        if (mezclada)
        {
            // El evento del incidente quedó despachado con la fila manual: se reencola para que el procesador baje la firma. Si no
            // hay ninguno (índice único: a lo sumo uno por validación) se publica uno nuevo.
            var reencolado = await repo.RequeueCompletedIdentityEventAsync(v.Id, now, ct).ConfigureAwait(false);
            if (!reencolado)
            {
                await events.PublishAsync(new IdentityValidationCompleted
                {
                    TenantId = v.TenantId,
                    ProcedureInstanceId = v.ProcedureInstanceId,
                    ValidationId = v.Id,
                    Provider = v.Provider,
                    Parte = v.PartyRole,
                    Estado = v.Status,
                    ProviderStatus = status.Status,
                    Score = status.Score,
                }, ct).ConfigureAwait(false);
                await repo.SaveChangesAsync(ct).ConfigureAwait(false);
            }
        }

        return (true, null, estadoPrevio, mezclada, v.Status, v.Provider);
    }
}
