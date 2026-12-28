using Flit.Tramites.Application.Identity;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>Resultado de reconciliar: estado (posiblemente actualizado) y si hubo cambio.</summary>
public sealed record ReconciliarIdentidadResult(string Status, bool Updated);

/// <summary>
/// Reconciliación on-demand de UNA validación de identidad: consulta su estado real en Kyverum
/// (<c>GET /v1/validations/{id}</c>) y lo aplica si ya es terminal. Fallback cuando el webhook no llegó
/// (p.ej. callback mal ruteado entre ambientes): el frontend puede pollear este endpoint en la pantalla
/// "Esperando validación" para desatascar en vivo. Idempotente: si ya está terminal, no hace nada.
/// </summary>
public sealed class ReconciliarIdentidadHandler(
    IProcedureInstanceRepository repo,
    IKyverumVerifyClient kyverum,
    IdentityValidationResultApplier applier,
    IIdentityValidationAuditLog audit,
    IBiometricRowLock? rowLock = null)
{
    public async Task<(ReconciliarIdentidadResult? Result, string? Error)> HandleAsync(
        Guid instanceId, Guid tenantId, Guid validationId, CancellationToken ct = default)
    {
        var v = await repo.GetBiometricByIdAsync(validationId, ct);
        if (v is null || v.TenantId != tenantId || v.ProcedureInstanceId != instanceId)
            return (null, "not_found");

        return await ReconcileAsync(v, ct);
    }

    /// <summary>
    /// Misma reconciliación on-demand por <c>validationId</c>, sin exigir trámite: cubre la validación ligada a un
    /// trámite y la prevalidación standalone (<c>ProcedureInstanceId</c> nulo). La usa el botón «Actualizar estado»
    /// del detalle de la persona (módulo Validaciones). <c>not_found</c> si no existe o es de otro tenant.
    /// </summary>
    public async Task<(ReconciliarIdentidadResult? Result, string? Error)> HandleByValidationAsync(
        Guid tenantId, Guid validationId, CancellationToken ct = default)
    {
        var v = await repo.GetBiometricByIdAsync(validationId, ct);
        if (v is null || v.TenantId != tenantId)
            return (null, "not_found");

        return await ReconcileAsync(v, ct);
    }

    /// <summary>
    /// Misma reconciliación on-demand para la validación PROPIA de un mandatario (sin trámite): consulta la más
    /// reciente de su ficha, que es la única que decide su firma (HU #13247). La ficha no tiene pantalla de espera
    /// que pollee como el trámite, así que la consulta al abrirla (y el botón «Consultar estado») cumplen ese papel.
    /// <c>not_found</c> cuando la ficha no tiene ninguna validación propia.
    /// </summary>
    public async Task<(ReconciliarIdentidadResult? Result, string? Error)> HandleMandatarioAsync(
        Guid mandateSignerId, CancellationToken ct = default)
    {
        var propias = await repo.ListMandatarioValidationsAsync([mandateSignerId], ct);
        if (propias.Count == 0)
            return (null, "not_found");

        var v = await repo.GetBiometricByIdAsync(propias[0].Id, ct);
        if (v is null)
            return (null, "not_found");

        // Mock o flujo manual: no hay proveedor que consultar; el estado de la fila es el vigente.
        if (!string.Equals(v.Provider, BiometricProviders.Kyverum, StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(v.KyverumVerificationId))
            return (new ReconciliarIdentidadResult(v.Status, false), null);

        return await ReconcileAsync(v, ct);
    }

    private async Task<(ReconciliarIdentidadResult? Result, string? Error)> ReconcileAsync(
        ProcedureInstanceBiometricValidation v, CancellationToken ct)
    {
        if (!string.Equals(v.Provider, BiometricProviders.Kyverum, StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(v.KyverumVerificationId))
            return (null, "no_kyverum");

        // Solo tiene sentido consultar mientras está pendiente; terminal → nada que reconciliar. El rechazo aplicado
        // antes de agotar los intentos se sigue consultando: la persona pudo aprobar en un intento posterior.
        if (v.Status is not (BiometricEstados.EnProceso or BiometricEstados.Enviado)
            && !BiometricRules.EsRechazoKyverumConIntentosDisponibles(v))
            return (new ReconciliarIdentidadResult(v.Status, false), null);

        KyverumVerifyStatus? status;
        try
        {
            status = await kyverum.GetStatusAsync(v.KyverumVerificationId!, v.PartyRole, ct);
        }
        catch (KyverumVerifyException ex)
        {
            await audit.LogAsync(new IdentityValidationAuditEntry(
                IdentityValidationAuditStages.Reconcile, IdentityValidationAuditOutcomes.Error,
                TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
                KyverumVerificationId: v.KyverumVerificationId, PartyRole: v.PartyRole,
                ErrorType: nameof(KyverumVerifyException), HttpStatus: ex.Transient ? 503 : 502,
                Message: "Reconciliación on-demand: falló la consulta de estado."), ct);
            return (null, ex.Transient ? "proveedor_no_disponible" : "proveedor_error");
        }

        if (status is null)
            return (new ReconciliarIdentidadResult(v.Status, false), null); // Kyverum no conoce el id.

        // Bug #15224 — se aplica bajo el bloqueo de la fila y sobre la fila releída: si entre la consulta y el guardado
        // activaron el flujo manual, el resultado de Kyverum no la pisa.
        var kyverumId = v.KyverumVerificationId;
        Func<CancellationToken, Task<(ReconciliarIdentidadResult? Result, string? Error)>> aplicar = async c =>
        {
            if (rowLock is not null)
            {
                var actual = await repo.GetBiometricByIdAsync(v.Id, c);
                if (actual is null
                    || !string.Equals(actual.Provider, BiometricProviders.Kyverum, StringComparison.OrdinalIgnoreCase)
                    || actual.KyverumVerificationId != kyverumId)
                    return (new ReconciliarIdentidadResult(actual?.Status ?? v.Status, false), null);
                v = actual;
            }

            return await AplicarAsync(v, status, c);
        };
        return rowLock is null ? await aplicar(ct) : await rowLock.RunLockedAsync(v.Id, aplicar, ct);
    }

    private async Task<(ReconciliarIdentidadResult? Result, string? Error)> AplicarAsync(
        ProcedureInstanceBiometricValidation v, KyverumVerifyStatus status, CancellationToken ct)
    {
        bool updated;
        try
        {
            // Reconcile manual = señal de actividad del gestor: recarga el presupuesto de sondeo del worker
            // (se persiste aunque Kyverum aún no resuelva, para que el worker vuelva a acompañar la espera).
            var revived = v.ReconcilePollCount != 0;
            if (revived)
                v.ReconcilePollCount = 0;

            updated = await IdentityValidationReconciler.ApplyStatusAsync(applier, v, status, DateTimeOffset.UtcNow, ct);
            if (updated || revived)
                await repo.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            // Falló al aplicar/guardar el resultado (p.ej. DbUpdateException). Antes esto propagaba un 500
            // "pelado" que NO quedaba en la bitácora; ahora el error REAL sí se registra para diagnóstico.
            await audit.LogAsync(new IdentityValidationAuditEntry(
                IdentityValidationAuditStages.Reconcile, IdentityValidationAuditOutcomes.Error,
                TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
                KyverumVerificationId: v.KyverumVerificationId, PartyRole: v.PartyRole,
                ErrorType: ex.GetType().Name, HttpStatus: 500,
                ProviderStatus: status.Status,
                Message: "Reconciliación on-demand: falló al guardar el resultado. " + Truncate(ex.GetBaseException().Message)), ct);
            return (null, "persist_error");
        }

        await audit.LogAsync(new IdentityValidationAuditEntry(
            IdentityValidationAuditStages.Reconcile,
            updated ? v.Status : IdentityValidationAuditOutcomes.Pending,
            TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id,
            KyverumVerificationId: v.KyverumVerificationId, PartyRole: v.PartyRole,
            ProviderStatus: status.Status,
            Message: updated ? "Reconciliación on-demand: estado sincronizado." : "Reconciliación on-demand: aún pendiente.",
            Detail: $"validado_at={status.AttemptAt ?? "<null>"}"), ct);

        return (new ReconciliarIdentidadResult(v.Status, updated), null);
    }

    /// <summary>Recorta el mensaje de error para la bitácora (evita textos enormes de EF/Npgsql).</summary>
    private static string Truncate(string message) =>
        string.IsNullOrEmpty(message) || message.Length <= 300 ? message : message[..300];
}
