using Flit.Tramites.Domain.Entities;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>
/// Épica #13202 — el flujo manual de identidad es una herramienta interna del Super Admin FLIT. Para la compañía y el
/// cliente la bitácora de una validación manual se ve como la de una validación biométrica normal: los eventos del flujo
/// manual se traducen a su equivalente normal (envío, notificación recibida, resultado aplicado, reenvío), sin mensajes
/// ni usuarios, y los que no tienen equivalente (consentimiento, consulta de imágenes, correo fallido, cancelaciones
/// internas) no se muestran. Los eventos que no son del flujo manual pasan intactos.
/// </summary>
public static class IdentityAuditParaCliente
{
    /// <summary>Código genérico que reemplaza el tipo de error técnico (p. ej. una excepción del proveedor) para la compañía.</summary>
    public const string ErrorProveedorGenerico = "error_proveedor";

    public static IReadOnlyList<IdentityAuditEventDto> Aplicar(IReadOnlyList<IdentityAuditEventDto> events)
    {
        var salida = new List<IdentityAuditEventDto>(events.Count);
        foreach (var e in events)
        {
            if (!EsManual(e.Stage))
            {
                // Eventos normales: se conservan etapa, resultado y código HTTP, pero sin mensajes ni estado del
                // proveedor ni nombres técnicos de excepción: la compañía no debe ver qué proveedor de identidad se usa.
                salida.Add(e with
                {
                    Message = null,
                    ProviderStatus = null,
                    ErrorType = e.ErrorType is null ? null : ErrorProveedorGenerico,
                    // HU #14937 — el autor es solo del Super Admin; el resultado y la acción sugerida sí viajan.
                    Autor = null,
                    AutorId = null,
                });
                continue;
            }
            var equivalente = Equivalente(e);
            if (equivalente is not null) salida.Add(equivalente);
        }
        return salida;
    }

    // Bug #15020 — «kyverum_recuperado» delata el proveedor y el flujo manual: para el cliente se ve como un resultado aprobado normal.
    public static bool EsManual(string stage) =>
        stage.Contains("manual", StringComparison.OrdinalIgnoreCase)
        || string.Equals(stage, IdentityValidationAuditStages.KyverumRecuperado, StringComparison.Ordinal);

    private static IdentityAuditEventDto? Equivalente(IdentityAuditEventDto e)
    {
        var (stage, outcome) = e.Stage switch
        {
            IdentityValidationAuditStages.ManualActivado => (IdentityValidationAuditStages.Send, IdentityValidationAuditOutcomes.Ok),
            IdentityValidationAuditStages.ManualEnlaceRegenerado => (IdentityValidationAuditStages.Resend, IdentityValidationAuditOutcomes.Ok),
            IdentityValidationAuditStages.ManualCapturaRecibida => (IdentityValidationAuditStages.WebhookReceived, IdentityValidationAuditOutcomes.Received),
            IdentityValidationAuditStages.ManualAprobado => (IdentityValidationAuditStages.WebhookApplied, IdentityValidationAuditOutcomes.Approved),
            IdentityValidationAuditStages.ManualRechazado => (IdentityValidationAuditStages.WebhookApplied, IdentityValidationAuditOutcomes.Rejected),
            IdentityValidationAuditStages.KyverumRecuperado => (IdentityValidationAuditStages.WebhookApplied, IdentityValidationAuditOutcomes.Approved),
            _ => (null, null),
        };
        if (stage is null || outcome is null) return null;
        return new IdentityAuditEventDto(
            e.OccurredAt, stage, outcome, HttpStatus: null, SignaturePresent: null, SecretPresent: null,
            DecryptOk: null, ProviderStatus: null, ErrorType: null, Message: null,
            // Bug #14634 — el motivo SÍ viaja (ya es texto seguro, lista cerrada): lo único que se
            // disfraza aquí es que la revisión fue manual, nunca el motivo del rechazo.
            RejectionReasonLabel: e.RejectionReasonLabel,
            // HU #14937/#14938 — el resultado y la acción sugerida sobreviven a la traducción de etapas; el autor no.
            Resultado: e.Resultado,
            AccionSugerida: e.AccionSugerida);
    }
}
