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
        ["kyverum_recuperado"] = "Aprobación recuperada",
    };

    private const string EtapaGenerica = "Evento de la validación";
    private const string ResultadoGenerico = "Resultado no especificado";
    private const string EstadoGenerico = "Estado no especificado";
    private const string ErrorGenerico = "Error de la validación";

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

    private static readonly Dictionary<string, string> Estados = new(StringComparer.OrdinalIgnoreCase)
    {
        ["aprobado"] = "Aprobado",
        ["rechazado"] = "Rechazado",
        ["pendiente"] = "Pendiente",
        ["enviado"] = "Enviado",
        ["expirado"] = "Expirado",
        ["en_proceso"] = "En proceso",
    };

    private static readonly Dictionary<string, string> Errores = new(StringComparer.Ordinal)
    {
        [IdentityAuditParaCliente.ErrorProveedorGenerico] = "Error al comunicar con el servicio de identidad",
        ["decrypt_failed"] = "Fallo al descifrar",
        ["firma_invalida"] = "Firma inválida",
        ["cuerpo_invalido"] = "Cuerpo inválido",
        ["timeout"] = "Tiempo de espera agotado",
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

        // Sin trámite no hay radicado: el archivo se nombra con el comienzo del id de la validación.
        var baseArchivo = radicado is null ? validationId.ToString("N")[..8] : null;
        return (new TrackingPdfContent("Trazabilidad de identidad", header, rows, baseArchivo), null);
    }

    internal static string Etapa(string stage) =>
        Etapas.TryGetValue(stage, out var t) ? t
        : stage.StartsWith("manual_", StringComparison.Ordinal) ? "Revisión de la validación"
        : EtapaGenerica;

    internal static string Resultado(IdentityAuditEventDto e)
    {
        var res = Resultados.TryGetValue(e.Outcome, out var r) ? r : ResultadoGenerico;
        if (e.HttpStatus is { } http)
            res = $"{res} (código {http})";
        var detalle = Detalle(e);
        return detalle is null ? res : $"{res} — {detalle}";
    }

    private static string? Detalle(IdentityAuditEventDto e)
    {
        if (!string.IsNullOrWhiteSpace(e.ErrorType))
            return Errores.TryGetValue(e.ErrorType, out var err) ? err : ErrorGenerico;
        if (e.Stage is "manual_aprobado" or "manual_rechazado")
            return e.Stage == "manual_aprobado" ? "Revisión aprobada" : "Revisión rechazada";
        if (e.Stage == "manual_activado")
            return "Revisión activada";
        if (e.Stage == "kyverum_recuperado")
            return "Se recuperó la aprobación de Kyverum"; // Bug #15020
        if (!string.IsNullOrWhiteSpace(e.RejectionReasonLabel))
            return TrackingPdfSaneo.Limpio(e.RejectionReasonLabel);
        if (!string.IsNullOrWhiteSpace(e.Message)
            && MensajeNeutro(UsuarioId.Replace(e.Message, "Un revisor")) is { } neutro
            && !string.IsNullOrWhiteSpace(neutro))
            return neutro;
        if (!string.IsNullOrWhiteSpace(e.ProviderStatus))
            return Estados.TryGetValue(e.ProviderStatus, out var est) ? $"Estado: {est}" : EstadoGenerico;
        return null;
    }

    /// <summary>
    /// Mensajes conocidos de la bitácora (los escriben el worker, el webhook y el envío) → texto neutro en español.
    /// Cualquier otro mensaje pasa por el saneo general de jerga.
    /// </summary>
    private static readonly (Regex Patron, string Neutro)[] MensajesConocidos =
    [
        (new Regex(@"^(Worker|Reconciliación on-demand):\s*aún pendiente\.?$", RegexOptions.IgnoreCase), "Aún pendiente"),
        (new Regex(@"^Worker:\s*estado sincronizado por consulta\.?$", RegexOptions.IgnoreCase), "Estado sincronizado"),
        (new Regex(@"^Worker:\s*enlace de captura vencido.*$", RegexOptions.IgnoreCase), "Enlace de captura vencido; la validación se cerró como expirada"),
        (new Regex(@"^Respaldo del webhook: sincronizado \(estado: [^;]*; intentos (\d+/\d+)\)\.?$", RegexOptions.IgnoreCase), "Estado sincronizado (intentos $1)"),
        (new Regex(@"^Falló la consulta de estado durante el respaldo del webhook\.?$", RegexOptions.IgnoreCase), "Falló la consulta de estado"),
        (new Regex(@"^Enviando validación a .*$", RegexOptions.IgnoreCase), "Envío de la validación"),
        (new Regex(@"^Create falló \(transitorio\).*$", RegexOptions.IgnoreCase), "El envío falló; se reintentará"),
        (new Regex(@"^Create OK: validación [a-z_]+, captura enviada\.?$", RegexOptions.IgnoreCase), "Validación en proceso; captura enviada"),
        (new Regex(@"^Resultado aplicado desde el webhook \(firma válida, (\w+)\)\.?$", RegexOptions.IgnoreCase), "Resultado aplicado ($1)"),
        (new Regex(@"^Webhook de intento rechazado contado \((\d+/\d+)\).*$", RegexOptions.IgnoreCase), "Intento rechazado contado ($1)"),
        (new Regex(@"^Webhook de intento rechazado ya contado.*$", RegexOptions.IgnoreCase), "Intento rechazado ya contado"),
        (new Regex(@"^Webhook de intento rechazado: NO terminal.*$", RegexOptions.IgnoreCase), "Intento rechazado; aún hay reintentos disponibles"),
        (new Regex(@"^Reenvío manual de la prevalidación a (.+?)\.?$", RegexOptions.IgnoreCase), "Reenvío de la prevalidación a $1"),
    ];

    internal static string? MensajeNeutro(string mensaje)
    {
        var m = mensaje.Trim();
        foreach (var (patron, neutro) in MensajesConocidos)
        {
            if (patron.IsMatch(m))
                return patron.Replace(m, neutro);
        }

        return TrackingPdfSaneo.Limpio(m);
    }

    /// <summary>Quien revisó, solo si la bitácora ya lo trae (Super Admin); nunca un id.</summary>
    private static string? Quien(IdentityAuditEventDto e) =>
        e.Revisor is { } r
            ? string.Join(" · ", new[] { r.Name, r.Role }.Where(x => !string.IsNullOrWhiteSpace(x)))
              is { Length: > 0 } q ? q : null
            : null;
}
