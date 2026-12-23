using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.Identity.Events;
using Flit.Tramites.Application.Identity.Rounds;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Identity;
using Microsoft.Extensions.Logging;

namespace Flit.Tramites.Application.UseCases.Persons;

/// <summary>
/// Implementa <see cref="IIdentityRejectionReissue"/> con el mismo núcleo de reenvío (<see cref="PrevalidacionResendService"/>):
/// el tope de rondas se valida ahí, así que sin rondas no se reemite nada. Aplica a validaciones de Kyverum,
/// sueltas o ligadas a un trámite (Bug #14720); un trámite anulado, revocado o borrado no reemite.
/// </summary>
internal sealed class IdentityRejectionReissueService(
    IKyverumVerifyClient kyverum,
    BiometricsProviderOptions providerOptions,
    IWebhookSecretProtector secretProtector,
    IIdentityValidationEventPublisher events,
    IIdentityValidationAuditLog audit,
    IIdentityRoundsPolicy? rounds = null,
    ILogger<IdentityRejectionReissueService>? logger = null,
    IIdentityActorNotifier? actorMail = null,
    IProcedureInstanceRepository? repo = null) : IIdentityRejectionReissue
{
    private readonly PrevalidacionResendService _resend = new(kyverum, providerOptions, secretProtector, events, rounds, repo);

    public async Task TryReissueAsync(ProcedureInstanceBiometricValidation validation, DateTimeOffset now, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(validation);
        // Bug #14720 — ya no se excluyen las validaciones de trámite: la reemisión conserva el trámite y la parte. Un trámite
        // anulado/revocado (congelado) o borrado no reemite: ese rechazo ya no es accionable.
        if (validation.CongeladaPorTramite || validation.ProcedureInstance?.DeletedAt is not null)
            return;
        if (!string.Equals(validation.Provider, BiometricProviders.Kyverum, StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(validation.KyverumVerificationId))
            return;

        try
        {
            // Ronda que acaba de cerrar en rechazo final (antes del reenvío, para que quede en el historial aunque el reenvío falle).
            var rondaCerrada = 1 + Math.Max(0, validation.ResendCount);
            await audit.LogAsync(new IdentityValidationAuditEntry(
                IdentityValidationAuditStages.RoundRejected, IdentityValidationAuditOutcomes.Rejected,
                TenantId: validation.TenantId, ValidationId: validation.Id, KyverumVerificationId: validation.KyverumVerificationId,
                PartyRole: validation.PartyRole, ProviderStatus: validation.ProviderStatus,
                Message: $"Ronda {rondaCerrada} cerrada en rechazo: el enlace usó {validation.Attempts} de {validation.MaxAttempts} intentos.",
                Detail: $"ronda={rondaCerrada}; intentos={validation.Attempts}/{validation.MaxAttempts}"), ct);

            var subject = new IdentitySubjectStandalone(validation.Name, validation.DocumentType, validation.DocumentNumber, validation.Email);
            // El error (p. ej. limite_rondas_alcanzado) no es una falla: significa que la persona ya no tiene rondas.
            var reenviosAntes = validation.ResendCount;
            var (error, _, _, captureUrl) = await _resend.ResendAsync(validation.TenantId, validation, subject, now, ct);
            // Bug #15224 — con un enlace manual abierto no se reemite: no es que se hayan agotado las rondas.
            if (error == PrevalidacionResendService.IdentidadManualError)
                return;
            if (error is not null)
            {
                await audit.LogAsync(new IdentityValidationAuditEntry(
                    IdentityValidationAuditStages.RoundExhausted, IdentityValidationAuditOutcomes.Rejected,
                    TenantId: validation.TenantId, ValidationId: validation.Id, KyverumVerificationId: validation.KyverumVerificationId,
                    PartyRole: validation.PartyRole, ErrorType: error,
                    Message: "Sin rondas disponibles: el rechazo queda como final.",
                    Detail: $"ronda={rondaCerrada}; motivo={error}"), ct);
                await AvisarActorAsync(validation, captureUrl: null, ct);
            }
            else if (!string.IsNullOrWhiteSpace(captureUrl))
            {
                await audit.LogAsync(new IdentityValidationAuditEntry(
                    IdentityValidationAuditStages.RoundReissued, IdentityValidationAuditOutcomes.Ok,
                    TenantId: validation.TenantId, ValidationId: validation.Id, KyverumVerificationId: validation.KyverumVerificationId,
                    PartyRole: validation.PartyRole,
                    Message: $"Ronda {rondaCerrada + 1} abierta: enlace nuevo con 0 de {validation.MaxAttempts} intentos.",
                    Detail: $"ronda={rondaCerrada + 1}"), ct);
                await audit.LogAsync(new IdentityValidationAuditEntry(
                    IdentityValidationAuditStages.Resend, IdentityValidationAuditOutcomes.Ok,
                    TenantId: validation.TenantId, ValidationId: validation.Id, KyverumVerificationId: validation.KyverumVerificationId,
                    PartyRole: validation.PartyRole,
                    Message: "Enlace de captura reenviado a la persona tras el rechazo (reemisión automática)."), ct);
                // Bug #14720 — el correo al titular lo manda FLIT. La ronda también cuenta si ese envío sale,
                // aunque Kyverum no haya confirmado el suyo (enviado: false).
                var salio = await AvisarActorAsync(validation, captureUrl, ct);
                if (salio && validation.ResendCount == reenviosAntes)
                    validation.ResendCount += 1;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // El rechazo ya quedó aplicado; una falla de la reemisión no lo revierte. Se reintenta en el siguiente sondeo.
            // Solo tipo de excepción e ids: nunca datos personales.
            if (logger is not null)
                ReissueLog.Failed(logger, ex.GetType().Name, validation.Id, validation.TenantId, validation.ProcedureInstanceId);
            await AvisarActorAsync(validation, captureUrl: null, ct);
        }
    }

    /// <summary>Correo al titular. <c>false</c> si no hay notificador, no hay correo o el canal no aceptó el envío.</summary>
    private async Task<bool> AvisarActorAsync(ProcedureInstanceBiometricValidation validation, string? captureUrl, CancellationToken ct)
    {
        if (actorMail is null)
            return false;
        return await actorMail.NotifyAsync(new IdentityActorNotice(
            validation.Id, validation.TenantId, validation.Email, validation.Name, captureUrl), ct);
    }
}

internal static partial class ReissueLog
{
    [LoggerMessage(EventId = 14720, Level = LogLevel.Warning,
        Message = "Reemisión automática tras rechazo falló ({ExceptionType}); el rechazo queda aplicado. Validation={ValidationId} Tenant={TenantId} Procedure={ProcedureInstanceId}")]
    public static partial void Failed(ILogger logger, string exceptionType, Guid validationId, Guid tenantId, Guid? procedureInstanceId);
}
