using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Identity;

namespace Flit.Tramites.Application.Identity;

/// <summary>
/// Bug #15314 — corrección del correo de una validación manual que espera captura (<c>manual_activo</c>, o <c>rechazado</c> con
/// motivo): la fila toma el correo nuevo, se rota el token (el enlace anterior deja de valer) y el enlace nuevo se envía al
/// correo corregido, con el motivo del rechazo si lo hay. No cambia el estado, el motivo ni <c>RegisteredEmail</c>. Lo usan el guardado de actores del trámite, la edición y el reenvío de la prevalidación.
/// </summary>
internal static class ManualContactCorrection
{
    public static bool AdmiteCorreoNuevo(ProcedureInstanceBiometricValidation v) => v.EsperaCapturaManual;

    /// <summary>Emite el token nuevo sobre la fila (sin persistir). El llamador hace <c>SaveChanges</c> y luego envía.</summary>
    public static string RotarEnlace(
        ProcedureInstanceBiometricValidation v, IManualCaptureTokenProtector tokenProtector, DateTimeOffset now)
    {
        var token = BiometricToken.Generate();
        v.RegenerarEnlaceManual(now, BiometricToken.Hash(token), tokenProtector.Protect(token));
        return token;
    }

    /// <summary>Con el cambio ya persistido: deja la traza del enlace nuevo y lo envía. <c>false</c> = el correo no salió.</summary>
    public static async Task<bool> AuditarYEnviarAsync(
        IManualCaptureLinkNotifier notifier,
        IIdentityValidationAuditLog audit,
        ProcedureInstanceBiometricValidation v,
        string token,
        Guid? userId,
        CancellationToken ct)
    {
        await audit.LogAsync(new IdentityValidationAuditEntry(
            IdentityValidationAuditStages.ManualEnlaceRegenerado, IdentityValidationAuditOutcomes.Ok,
            TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id, PartyRole: v.PartyRole,
            Message: "Enlace de captura manual nuevo; el anterior dejó de valer.",
            Detail: $"expira_at={v.ExpiresAt:O}; reenvios_acumulados={v.ResendCount}{Usuario(userId)}"), ct).ConfigureAwait(false);

        var motivo = string.Equals(v.Status, BiometricEstados.Rechazado, StringComparison.Ordinal)
            ? ManualRejectionReasons.LabelFor(v.RejectionReasonCode)
            : null;
        return await ManualCaptureLinkDelivery.SendAsync(notifier, audit, v, token, ct, motivo).ConfigureAwait(false);
    }

    /// <summary>Traza de quién cambió el contacto, con antes/después SIEMPRE enmascarados (Habeas Data).</summary>
    public static IdentityValidationAuditEntry CambioDeContacto(
        ProcedureInstanceBiometricValidation v, string nombreAnterior, string correoAnterior, Guid? userId)
    {
        var cambios = new List<string>(2);
        if (!string.Equals(correoAnterior.Trim(), v.Email.Trim(), StringComparison.OrdinalIgnoreCase))
            cambios.Add($"correo_anterior={Correo(correoAnterior)}; correo_nuevo={Correo(v.Email)}");
        if (!string.Equals(nombreAnterior.Trim(), v.Name.Trim(), StringComparison.Ordinal))
            cambios.Add($"nombre_anterior={Nombre(nombreAnterior)}; nombre_nuevo={Nombre(v.Name)}");

        return new IdentityValidationAuditEntry(
            IdentityValidationAuditStages.ContactEdited, IdentityValidationAuditOutcomes.Ok,
            TenantId: v.TenantId, ProcedureInstanceId: v.ProcedureInstanceId, ValidationId: v.Id, PartyRole: v.PartyRole,
            Message: "Corrección de datos de contacto de la validación manual.",
            Detail: string.Join("; ", cambios) + Usuario(userId));
    }

    private static string Usuario(Guid? userId) =>
        userId is { } id && id != Guid.Empty ? $"; usuario={id}" : string.Empty;

    private static string Correo(string correo) => UseCases.Persons.EditarPrevalidacionHandler.MaskEmail(correo);

    private static string Nombre(string nombre) =>
        string.IsNullOrWhiteSpace(nombre) ? "***" : $"{nombre.Trim()[..1]}***";
}
