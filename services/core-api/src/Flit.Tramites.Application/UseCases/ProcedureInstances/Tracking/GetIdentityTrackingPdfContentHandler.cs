using System.Text.RegularExpressions;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking;

/// <summary>
/// Épica #14781 — contenido del PDF de la trazabilidad de identidad. Mismo origen que
/// <c>GET /tramites/biometric-validations/{id}/audit</c> (<see cref="GetIdentityAuditByValidationHandler"/>):
/// el llamador entrega la bitácora YA saneada según el rol (Super Admin con revisor; el resto sin él),
/// de modo que el PDF nunca muestra más que la pantalla. Textos neutros: nada de proveedor ni de flujo manual.
/// </summary>
public sealed class GetIdentityTrackingPdfContentHandler(IProcedureInstanceRepository repo)
{
    public const string NoEncontrado = "not_found";

    private static readonly Dictionary<string, string> Etapas = new(StringComparer.Ordinal)
    {
        ["send"] = "Envío de la validación",
        ["send_response"] = "Respuesta de la validación",
        ["send_error"] = "Error de envío",
        ["webhook_received"] = "Notificación recibida",
        ["webhook_not_verifiable"] = "Notificación no verificable",
        ["ronda_rechazada"] = "Ronda cerrada en rechazo",
        ["ronda_reemitida"] = "Ronda nueva: enlace reemitido",
        ["ronda_agotada"] = "Rechazo final: sin rondas disponibles",
        ["webhook_signature_invalid"] = "Firma de notificación inválida",
        ["webhook_applied"] = "Resultado aplicado",
        ["reconcile"] = "Consulta de estado",
        ["expired"] = "Cierre por vencimiento",
        ["contact_edited"] = "Datos de contacto editados",
        ["resend"] = "Reenvío",
    };

    private static readonly Dictionary<string, string> Resultados = new(StringComparer.Ordinal)
    {
        ["ok"] = "OK",
        ["error"] = "Error",
        ["received"] = "Recibido",
        ["not_found"] = "No encontrado",
        ["aprobado"] = "Aprobado",
        ["rechazado"] = "Rechazado",
        ["pendiente"] = "Pendiente",
        ["secret_missing"] = "Secreto ausente",
        ["decrypt_failed"] = "Fallo al descifrar",
        ["firma_invalida"] = "Firma inválida",
        ["proveedor_no_disponible"] = "Servicio no disponible",
        ["expirado"] = "Expirado",
        ["cuerpo_invalido"] = "Cuerpo inválido",
    };

    private static readonly Regex UsuarioId = new(
        @"(?:El )?usuario [0-9a-f-]{36}", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public async Task<(TrackingPdfContent? Content, string? Error)> HandleAsync(
        Guid tenantId,
        Guid validationId,
        Func<IdentityAuditResponse, CancellationToken, Task<IdentityAuditResponse>> sanear,
        GetIdentityAuditByValidationHandler audit,
        CancellationToken ct = default)
    {
        var (response, error) = await audit.HandleAsync(tenantId, validationId, ct);
        if (error is not null || response is null)
            return (null, NoEncontrado);
        response = await sanear(response, ct);

        var validation = await repo.GetBiometricByIdAsync(validationId, ct);
        if (validation is null || validation.TenantId != tenantId)
            return (null, NoEncontrado);

        string? radicado = null;
        string? placa = null;
        string? cliente = null;
        if (validation.ProcedureInstanceId is { } instanceId
            && await repo.GetByIdAsync(instanceId, tenantId, ct) is { } instance)
        {
            radicado = instance.ReferenceNumber;
            placa = instance.Plate;
            var clientes = await repo.GetTenantNamesAsync([instance.TenantId], ct);
            cliente = clientes.TryGetValue(instance.TenantId, out var c) ? c : null;
        }

        var persona = string.Join(" · ", new[] { validation.DocumentNumber, validation.Name }
            .Where(x => !string.IsNullOrWhiteSpace(x)));
        var header = new TrackingPdfHeader(
            radicado ?? "Validación sin trámite", placa, cliente, null, null,
            persona.Length == 0 ? null : persona);

        var rows = response.Events
            .OrderBy(e => e.OccurredAt)
            .Select(e => new TrackingPdfRow(
                "evento",
                $"{Etapa(e.Stage)}: {Resultado(e)}",
                e.OccurredAt,
                Quien(e),
                null,
                null,
                null))
            .ToList();

        return (new TrackingPdfContent("Trazabilidad de identidad", header, rows), null);
    }

    internal static string Etapa(string stage) =>
        Etapas.TryGetValue(stage, out var t) ? t
        : stage.StartsWith("manual_", StringComparison.Ordinal) ? "Revisión de la validación"
        : Neutro(stage);

    internal static string Resultado(IdentityAuditEventDto e)
    {
        var res = Resultados.TryGetValue(e.Outcome, out var r) ? r : Neutro(e.Outcome);
        if (e.HttpStatus is { } http)
            res = $"{res} (HTTP {http})";
        var detalle = Detalle(e);
        return detalle is null ? res : $"{res} — {detalle}";
    }

    private static string? Detalle(IdentityAuditEventDto e)
    {
        if (e.ErrorType == IdentityAuditParaCliente.ErrorProveedorGenerico)
            return "Error al comunicar con el servicio de identidad";
        if (!string.IsNullOrWhiteSpace(e.ErrorType))
            return Neutro(e.ErrorType);
        if (e.Stage is "manual_aprobado" or "manual_rechazado")
        {
            return e.Stage == "manual_aprobado" ? "Revisión aprobada" : "Revisión rechazada";
        }
        if (e.Stage == "manual_activado")
            return "Revisión activada";
        if (!string.IsNullOrWhiteSpace(e.RejectionReasonLabel))
            return e.RejectionReasonLabel;
        if (!string.IsNullOrWhiteSpace(e.Message))
            return Neutro(UsuarioId.Replace(e.Message, "Un revisor"));
        if (!string.IsNullOrWhiteSpace(e.ProviderStatus))
            return $"Estado: {Neutro(e.ProviderStatus)}";
        return null;
    }

    /// <summary>Quien revisó, solo si la bitácora ya lo trae (Super Admin); nunca un id.</summary>
    private static string? Quien(IdentityAuditEventDto e) =>
        e.Revisor is { } r
            ? string.Join(" · ", new[] { r.Name, r.Role }.Where(x => !string.IsNullOrWhiteSpace(x)))
              is { Length: > 0 } q ? q : null
            : null;

    /// <summary>El usuario nunca ve la tecnología: se reemplazan los nombres del proveedor y el flujo manual.</summary>
    internal static string Neutro(string texto)
    {
        var t = Regex.Replace(texto, "kyverum", "el servicio de identidad", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, "proveedor(es)?", "servicio", RegexOptions.IgnoreCase);
        return Regex.Replace(t, "manual(es|mente)?", "en revisión", RegexOptions.IgnoreCase);
    }
}
