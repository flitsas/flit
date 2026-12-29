using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Identity;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>Una fila de la bitácora de identidad, expuesta a la API (sin secretos ni PII).</summary>
public sealed record IdentityAuditEventDto(
    DateTimeOffset OccurredAt,
    string Stage,
    string Outcome,
    int? HttpStatus,
    bool? SignaturePresent,
    bool? SecretPresent,
    bool? DecryptOk,
    string? ProviderStatus,
    string? ErrorType,
    string? Message,
    // Bug #14634 — motivo YA homologado (lista cerrada, HU #13299) de ESTE evento puntual de rechazo
    // manual: a diferencia de BiometricValidationDto.RejectionReason (que la siguiente captura borra),
    // este queda fijo en la bitácora, así que un hito histórico sigue mostrando por qué se rechazó
    // aunque la validación ya se haya vuelto a intentar o aprobar. Ya es texto seguro (no delata el
    // mecanismo), así que se expone igual a todos (ver IdentityAuditParaCliente.Equivalente).
    string? RejectionReasonLabel = null,
    // Quién activó (manual_activado) o aprobó/rechazó (manual_aprobado/manual_rechazado) (nombre, correo, rol): SOLO para Super Admin.
    // Se resuelve al leer (la auditoría no guarda PII); null para cualquier otro caller.
    ReviewerInfo? Revisor = null,
    // Solo uso interno (resolver al revisor): nunca se serializa.
    [property: JsonIgnore] Guid? RevisorId = null,
    // HU #14937 (Feature #14936) — resultado normalizado del evento para la línea de tiempo: aprobado | rechazado |
    // intento_rechazado | nueva_validacion | null. Se calcula al leer a partir de la etapa/desenlace (ver IdentityAuditResultado).
    string? Resultado = null,
    // HU #14937 — nombre de quien envió/reenvió (o resolvió el flujo manual): SOLO Super Admin; null para el resto y sin usuario registrado.
    string? Autor = null,
    // HU #14938 — qué hacer tras un rechazo (resultado rechazado/intento_rechazado): del catálogo para motivos manuales, genérica para el resto.
    string? AccionSugerida = null,
    // Solo uso interno: guid de quien envió/reenvió/resolvió; nunca se serializa.
    [property: JsonIgnore] Guid? AutorId = null,
    // Bug #15279 — solo en la etapa identidad_vencida: true si el trámite conserva la firma; null sin trámite.
    bool? ConservaFirma = null,
    // Bug #15279 — el evento viene de una validación ANTERIOR (ya vencida) de la misma persona en el trámite.
    Guid? ValidacionAnteriorId = null);

/// <summary>Completa <see cref="IdentityAuditEventDto.Revisor"/> para el Super Admin resolviendo el usuario al leer.</summary>
public static class IdentityAuditRevisor
{
    private static readonly Regex UsuarioEnDetalle = new(@"usuario=([0-9a-fA-F-]{36})", RegexOptions.Compiled);

    /// <summary>
    /// Extrae el guid de <c>usuario=&lt;guid&gt;</c> del Detail de un evento manual_activado (quien activó el flujo manual) o
    /// manual_aprobado/manual_rechazado (quien lo resolvió),
    /// o de un send/resend (HU #14937: quién envió o reenvió el enlace).
    /// </summary>
    public static Guid? ExtraerUsuario(string stage, string? detail)
    {
        if (stage is not (IdentityValidationAuditStages.ManualActivado
            or IdentityValidationAuditStages.ManualAprobado
            or IdentityValidationAuditStages.ManualRechazado
            or IdentityValidationAuditStages.KyverumRecuperado
            or IdentityValidationAuditStages.VencidaPorAdmin
            or IdentityValidationAuditStages.Send
            or IdentityValidationAuditStages.Resend))
            return null;
        var m = detail is null ? null : UsuarioEnDetalle.Match(detail);
        return m is { Success: true } && Guid.TryParse(m.Groups[1].Value, out var id) ? id : null;
    }

    private static bool EsEventoManual(string stage) =>
        stage is IdentityValidationAuditStages.ManualActivado
            or IdentityValidationAuditStages.ManualAprobado
            or IdentityValidationAuditStages.ManualRechazado;

    /// <summary>
    /// Rellena <c>Revisor</c> en los eventos manual_activado/manual_aprobado/manual_rechazado. El llamador DEBE haber verificado que es Super Admin.
    /// </summary>
    public static async Task<IdentityAuditResponse> AplicarAsync(
        IdentityAuditResponse response, IReviewerDirectory directory, CancellationToken ct = default)
    {
        var ids = response.Events.Where(e => e.AutorId is not null).Select(e => e.AutorId!.Value).Distinct().ToList();
        if (ids.Count == 0)
            return response;

        var map = await directory.ResolveAsync(ids, ct).ConfigureAwait(false);
        var events = response.Events
            .Select(e =>
            {
                if (e.AutorId is not { } id)
                    return e;
                var info = map.TryGetValue(id, out var found) ? found : new ReviewerInfo(null, null, null);
                // Revisor (nombre, correo, rol) sigue siendo solo de los eventos manuales; Autor (nombre) aplica también a send/resend.
                return e with
                {
                    Revisor = EsEventoManual(e.Stage) ? info : e.Revisor,
                    Autor = string.IsNullOrWhiteSpace(info.Name) ? null : info.Name,
                };
            })
            .ToList();
        return response with { Events = events };
    }
}

/// <summary>Valores de <see cref="IdentityAuditEventDto.Resultado"/> (HU #14937).</summary>
public static class IdentityAuditResultado
{
    public const string Aprobado = "aprobado";
    public const string Rechazado = "rechazado";
    public const string IntentoRechazado = "intento_rechazado";
    public const string NuevaValidacion = "nueva_validacion";
    public const string SolicitudRevision = "solicitud_revision";
    /// <summary>Bug #15224 — el enlace venció o se canceló en Verify: no es un intento de la persona.</summary>
    public const string Expirado = "expirado";
}

internal static class IdentityAuditEventMapper
{
    private static readonly Regex MotivoEnDetalle = new("motivo=([^;\"]+)", RegexOptions.Compiled);
    private static readonly Regex ConteoEnDetalle = new(@"conteo=(\d+)/(\d+)", RegexOptions.Compiled);

    /// <summary>
    /// Kyverum a veces avisa el intento que ya cerró la ronda después de que FLIT abrió la siguiente.
    /// Ese aviso no es un intento del enlace nuevo: llega en el mismo cierre. Un intento de verdad,
    /// con otro motivo, queda fuera de esta ventana.
    /// </summary>
    private static readonly TimeSpan AvisoTardioDelCierre = TimeSpan.FromMinutes(3);

    /// <summary>Estado del proveedor del aviso de reapertura (Kyverum <c>validation.reopened</c>).</summary>
    internal const string EventoReabierta = "validation.reopened";

    /// <summary>
    /// Mapea la bitácora completa (orden cronológico): calcula <c>resultado</c>, motivo y acción sugerida por evento y
    /// deja UN solo resultado por ronda (HU #14937: un webhook_applied/reconcile repetido no duplica el hito).
    /// </summary>
    public static List<IdentityAuditEventDto> ToDtos(IReadOnlyList<IdentityValidationAuditEvent> events)
    {
        var resultados = events.Select(Resultado).ToArray();
        var ronda = 0;
        var rondas = new int[events.Count];
        for (var i = 0; i < events.Count; i++)
        {
            // ronda_reemitida abre ronda (enlace nuevo); el resend automático que la sigue es la misma ronda, no otra.
            var sigueAReemision = events[i].Stage == IdentityValidationAuditStages.Resend
                && i > 0 && events[i - 1].Stage == IdentityValidationAuditStages.RoundReissued;
            if (AbreRonda(events[i], resultados[i]) && !sigueAReemision)
                ronda++;
            rondas[i] = ronda;
        }

        // ronda_rechazada (Kyverum cierra la ronda en rechazo final): es el rechazo terminal de esa ronda, salvo que otro
        // evento de la misma ronda (webhook_applied, revisión manual) ya lo narre; entonces queda como fila sin resultado.
        for (var i = 0; i < events.Count; i++)
        {
            if (events[i].Stage != IdentityValidationAuditStages.RoundRejected)
                continue;
            var yaNarrado = Enumerable.Range(0, events.Count).Any(j =>
                j != i && rondas[j] == rondas[i] && resultados[j] == IdentityAuditResultado.Rechazado);
            resultados[i] = yaNarrado ? null : IdentityAuditResultado.Rechazado;
        }

        // El cierre terminal se anota en dos pasos: ApplyAsync reemite (ronda_rechazada, ronda_reemitida, resend)
        // y después se escribe webhook_applied. Esa fila es el mismo cierre, no un rechazo del enlace nuevo.
        for (var i = 0; i < events.Count; i++)
        {
            if (events[i].Stage != IdentityValidationAuditStages.WebhookApplied
                || resultados[i] != IdentityAuditResultado.Rechazado)
                continue;
            var cierre = -1;
            for (var j = i - 1; j >= 0; j--)
            {
                if (events[j].Stage == IdentityValidationAuditStages.RoundRejected)
                {
                    cierre = j;
                    break;
                }
            }
            if (cierre < 0)
                continue;
            var intentoNuevo = false;
            for (var j = cierre + 1; j < i; j++)
            {
                if (events[j].Stage == IdentityValidationAuditStages.WebhookReceived)
                {
                    intentoNuevo = true;
                    break;
                }
            }
            if (!intentoNuevo)
                resultados[i] = null;
        }

        // El mismo cierre, avisado tarde: un webhook_received de intento que llega después de abrir
        // la ronda siguiente repite el rechazo que ya se narró. No es un intento del enlace nuevo.
        for (var i = 0; i < events.Count; i++)
        {
            if (events[i].Stage != IdentityValidationAuditStages.WebhookReceived
                || resultados[i] != IdentityAuditResultado.IntentoRechazado)
                continue;
            if (!EsAvisoTardioDelCierre(events, i, out var cierre))
                continue;
            var motivoCierre = MotivoPropioDelCierre(events, cierre);
            var motivoAviso = MotivoDe(events[i].Detail);
            if (motivoCierre is not null && motivoAviso is not null
                && !string.Equals(motivoCierre, motivoAviso, StringComparison.Ordinal))
                continue;
            resultados[i] = null;
        }

        var vistos = new HashSet<(int Ronda, string Resultado)>();
        var salida = new List<IdentityAuditEventDto>(events.Count);
        for (var i = 0; i < events.Count; i++)
        {
            var e = events[i];
            var resultado = resultados[i];
            if (resultado is IdentityAuditResultado.Aprobado or IdentityAuditResultado.Rechazado or IdentityAuditResultado.Expirado
                && !vistos.Add((rondas[i], resultado)))
                continue;
            // Un reconcile que ya aplicó el mismo veredicto de la ronda repite el hito: se deja el del webhook/revisión.
            if (resultado is null && EsReconcileConVeredicto(e, out var veredicto)
                && Enumerable.Range(0, events.Count).Any(j => j != i && rondas[j] == rondas[i] && resultados[j] == veredicto))
                continue;

            // Bug #15224 — si el veredicto llegó solo por consulta (sin aviso), ese reconcile ES el hito.
            if (resultado is null && EsReconcileConVeredicto(e, out var porConsulta))
            {
                if (!vistos.Add((rondas[i], porConsulta)))
                    continue;
                resultado = porConsulta;
            }

            var motivo = Motivo(events, i, resultado);
            salida.Add(ToDto(e, resultado, motivo));
        }

        for (var i = 0; i < salida.Count; i++)
        {
            if (salida[i].Resultado != IdentityAuditResultado.Rechazado)
                continue;
            var cuando = salida[i].OccurredAt;
            DateTimeOffset? reemite = null;
            DateTimeOffset? agota = null;
            foreach (var e in events)
            {
                if (e.OccurredAt < cuando)
                    continue;
                if (e.Stage == IdentityValidationAuditStages.RoundReissued && reemite is null)
                    reemite = e.OccurredAt;
                if (e.Stage == IdentityValidationAuditStages.RoundExhausted && agota is null)
                    agota = e.OccurredAt;
            }
            if (agota is not null && (reemite is null || agota < reemite))
                salida[i] = salida[i] with { AccionSugerida = ManualRejectionReasons.AccionSinRondas };
            else if (reemite is not null)
                salida[i] = salida[i] with { AccionSugerida = ManualRejectionReasons.AccionEnlaceYaEnviado };
        }

        return salida;
    }

    /// <summary>Mapeo individual (sin deduplicar): útil para pruebas y para quien solo tiene un evento.</summary>
    public static IdentityAuditEventDto ToDto(IdentityValidationAuditEvent e) => ToDto(e, Resultado(e), Motivo([e], 0, Resultado(e)));

    private static IdentityAuditEventDto ToDto(IdentityValidationAuditEvent e, string? resultado, (string? Label, string? Code) motivo)
    {
        var rechazo = resultado is IdentityAuditResultado.Rechazado or IdentityAuditResultado.IntentoRechazado;
        var usuario = IdentityAuditRevisor.ExtraerUsuario(e.Stage, e.Detail);
        return new IdentityAuditEventDto(
            e.OccurredAt, e.Stage, e.Outcome, e.HttpStatus,
            e.SignaturePresent, e.SecretPresent, e.DecryptOk,
            e.ProviderStatus, e.ErrorType, e.Message,
            RejectionReasonLabel: rechazo ? motivo.Label : null,
            RevisorId: usuario is not null && e.Stage.StartsWith("manual", StringComparison.Ordinal) ? usuario : null,
            Resultado: resultado,
            AccionSugerida: rechazo
                ? (ManualRejectionReasons.ActionFor(motivo.Code) ?? ManualRejectionReasons.AccionGenerica)
                : null,
            AutorId: usuario);
    }

    /// <summary>Regla de resultado por evento (contrato del Feature #14936).</summary>
    internal static string? Resultado(IdentityValidationAuditEvent e)
    {
        switch (e.Stage)
        {
            case IdentityValidationAuditStages.ManualAprobado:
            case IdentityValidationAuditStages.KyverumRecuperado: // Bug #15020 — la aprobación recuperada de Kyverum
                return IdentityAuditResultado.Aprobado;
            case IdentityValidationAuditStages.ManualRechazado:
            case IdentityValidationAuditStages.RoundRejected:
                return IdentityAuditResultado.Rechazado;
            case IdentityValidationAuditStages.WebhookApplied:
                if (string.Equals(e.ProviderStatus, EventoReabierta, StringComparison.Ordinal))
                    return IdentityAuditResultado.NuevaValidacion;
                if (string.Equals(e.Outcome, IdentityValidationAuditOutcomes.Approved, StringComparison.Ordinal))
                    return IdentityAuditResultado.Aprobado;
                return string.Equals(e.Outcome, IdentityValidationAuditOutcomes.Rejected, StringComparison.Ordinal)
                    ? IdentityAuditResultado.Rechazado
                    : null;
            case IdentityValidationAuditStages.WebhookReceived
                when string.Equals(e.ProviderStatus, KyverumWebhookHandler.EventoSolicitudRevision, StringComparison.Ordinal):
                return IdentityAuditResultado.SolicitudRevision;
            // Antes que el intento: las filas anteriores al arreglo guardaron el vencimiento como intento pendiente.
            case IdentityValidationAuditStages.WebhookReceived
                when string.Equals(e.ProviderStatus, "validation.expired", StringComparison.OrdinalIgnoreCase):
                return IdentityAuditResultado.Expirado;
            case IdentityValidationAuditStages.WebhookReceived
                when string.Equals(e.Outcome, IdentityValidationAuditOutcomes.Pending, StringComparison.Ordinal):
                // Intento rechazado CON intentos disponibles: el conteo n/max trae n < max (al llegar a max el rechazo
                // terminal es el webhook_applied siguiente).
                var m = e.Detail is null ? null : ConteoEnDetalle.Match(e.Detail);
                return m is { Success: true }
                    && int.TryParse(m.Groups[1].Value, out var n) && int.TryParse(m.Groups[2].Value, out var max) && n < max
                        ? IdentityAuditResultado.IntentoRechazado
                        : null;
            default:
                return null;
        }
    }

    private static bool AbreRonda(IdentityValidationAuditEvent e, string? resultado) =>
        resultado == IdentityAuditResultado.NuevaValidacion
        || e.Stage is IdentityValidationAuditStages.Send or IdentityValidationAuditStages.Resend
            or IdentityValidationAuditStages.ManualActivado or IdentityValidationAuditStages.ManualEnlaceRegenerado
            or IdentityValidationAuditStages.ManualCapturaRecibida or IdentityValidationAuditStages.RoundReissued;

    private static bool EsReconcileConVeredicto(IdentityValidationAuditEvent e, out string veredicto)
    {
        veredicto = string.Empty;
        if (e.Stage != IdentityValidationAuditStages.Reconcile)
            return false;
        if (string.Equals(e.Outcome, IdentityValidationAuditOutcomes.Approved, StringComparison.Ordinal))
            veredicto = IdentityAuditResultado.Aprobado;
        else if (string.Equals(e.Outcome, IdentityValidationAuditOutcomes.Rejected, StringComparison.Ordinal))
            veredicto = IdentityAuditResultado.Rechazado;
        else if (string.Equals(e.Outcome, BiometricEstados.Expirado, StringComparison.Ordinal))
            veredicto = IdentityAuditResultado.Expirado;
        else
            return false;
        return true;
    }

    /// <summary>
    /// Motivo del rechazo: manual = etiqueta del catálogo (el código sale en <c>Code</c>); Kyverum = texto del motivo guardado en
    /// el Detail (<c>motivo=</c>) del propio evento o, para un intento, del reconcile que lo enriqueció justo después.
    /// </summary>
    private static (string? Label, string? Code) Motivo(
        IReadOnlyList<IdentityValidationAuditEvent> events, int i, string? resultado)
    {
        if (resultado is not (IdentityAuditResultado.Rechazado or IdentityAuditResultado.IntentoRechazado))
            return (null, null);

        var e = events[i];
        if (e.Stage == IdentityValidationAuditStages.ManualRechazado)
        {
            var code = MotivoDe(e.Detail);
            return (ManualRejectionReasons.LabelFor(code), code);
        }

        var texto = MotivoDe(e.Detail);
        if (texto is null && e.Stage == IdentityValidationAuditStages.RoundRejected)
        {
            // El motivo de Kyverum quedó en el último evento de la ronda que lo trae (webhook o reconcile previo).
            for (var j = i - 1; j >= 0; j--)
            {
                if (events[j].Stage is IdentityValidationAuditStages.Send or IdentityValidationAuditStages.Resend
                    or IdentityValidationAuditStages.RoundReissued)
                    break;
                texto = MotivoDe(events[j].Detail);
                if (texto is not null)
                    break;
            }
        }
        if (texto is null && e.Stage == IdentityValidationAuditStages.RoundRejected)
            texto = MotivoDelAvisoTardio(events, i);
        if (texto is null && resultado == IdentityAuditResultado.IntentoRechazado)
        {
            for (var j = i + 1; j < events.Count; j++)
            {
                if (events[j].Stage != IdentityValidationAuditStages.Reconcile)
                    break;
                texto = MotivoDe(events[j].Detail);
                if (texto is not null)
                    break;
            }
        }
        return (texto, null);
    }

    /// <summary>
    /// El aviso de intento cae después de <c>ronda_reemitida</c> y dentro de la ventana del mismo cierre,
    /// y antes hubo un <c>ronda_rechazada</c>. Si el motivo es otro, es un intento del enlace nuevo.
    /// </summary>
    private static bool EsAvisoTardioDelCierre(
        IReadOnlyList<IdentityValidationAuditEvent> events, int webhook, out int cierre)
    {
        cierre = -1;
        var reemite = -1;
        for (var j = webhook - 1; j >= 0; j--)
        {
            if (events[j].Stage == IdentityValidationAuditStages.RoundReissued)
            {
                reemite = j;
                break;
            }
        }
        if (reemite < 0 || events[webhook].OccurredAt - events[reemite].OccurredAt > AvisoTardioDelCierre)
            return false;
        for (var j = reemite - 1; j >= 0; j--)
        {
            if (events[j].Stage == IdentityValidationAuditStages.RoundRejected)
            {
                cierre = j;
                return true;
            }
            if (events[j].Stage is IdentityValidationAuditStages.Send or IdentityValidationAuditStages.Resend
                or IdentityValidationAuditStages.RoundReissued)
                break;
        }
        return false;
    }

    /// <summary>Motivo que ya trae el cierre, sin mirar el aviso que llegó después de reabrir la ronda.</summary>
    private static string? MotivoPropioDelCierre(IReadOnlyList<IdentityValidationAuditEvent> events, int cierre)
    {
        var texto = MotivoDe(events[cierre].Detail);
        if (texto is not null)
            return texto;
        for (var j = cierre - 1; j >= 0; j--)
        {
            if (events[j].Stage is IdentityValidationAuditStages.Send or IdentityValidationAuditStages.Resend
                or IdentityValidationAuditStages.RoundReissued)
                break;
            texto = MotivoDe(events[j].Detail);
            if (texto is not null)
                return texto;
        }
        return null;
    }

    /// <summary>Motivo del primer aviso tardío del mismo cierre. No toma el de un intento posterior con otro texto.</summary>
    private static string? MotivoDelAvisoTardio(IReadOnlyList<IdentityValidationAuditEvent> events, int cierre)
    {
        DateTimeOffset? reemite = null;
        for (var j = cierre + 1; j < events.Count; j++)
        {
            if (events[j].Stage == IdentityValidationAuditStages.RoundReissued && reemite is null)
                reemite = events[j].OccurredAt;
            if (reemite is null)
                continue;
            if (events[j].OccurredAt - reemite.Value > AvisoTardioDelCierre)
                break;
            var texto = MotivoDe(events[j].Detail);
            if (texto is not null)
                return texto;
        }
        return null;
    }

    private static string? MotivoDe(string? detail)
    {
        var match = detail is null ? null : MotivoEnDetalle.Match(detail);
        var v = match is { Success: true } ? match.Groups[1].Value.Trim() : null;
        return string.IsNullOrEmpty(v) ? null : v;
    }
}

/// <summary>
/// Respuesta de la bitácora. <paramref name="ReferencedFromOtherProcedure"/> es true cuando la
/// identidad está "reutilizada": la validación es del mismo tenant/cliente pero se realizó en OTRO
/// trámite (HU #10350) y aquí solo se referencia. En ese caso la bitácora existe y es válida (es la
/// misma fila de validación); la UI lo explica en vez de mostrar un error de "no encontrada".
/// </summary>
public sealed record IdentityAuditResponse(
    Guid ValidationId,
    IReadOnlyList<IdentityAuditEventDto> Events,
    bool ReferencedFromOtherProcedure = false,
    // Bug #15224 — vista de soporte, SOLO Super Admin: para el resto se omite del JSON.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IdentitySoporteDto? Soporte = null);

/// <summary>
/// Devuelve la bitácora (solo lectura) del ciclo de una validación de identidad: envío, llegada del webhook,
/// si se descifró el secreto o no, firma, resultado y reconciliaciones. Para diagnosticar "qué pasó" desde la
/// API sin entrar a la BD ni a los logs del pod. Tenant-scoped: la validación debe ser del mismo tenant.
/// </summary>
public sealed class GetIdentityAuditHandler(IProcedureInstanceRepository repo)
{
    public async Task<(IdentityAuditResponse? Result, string? Error)> HandleAsync(
        Guid instanceId, Guid tenantId, Guid validationId, CancellationToken ct = default)
    {
        var v = await repo.GetBiometricByIdAsync(validationId, ct);
        // "No encontrada" real: no existe o es de otro tenant. El tenant sigue siendo la frontera dura.
        if (v is null || v.TenantId != tenantId)
            return (null, "not_found");

        // HU #10350 — identidad reutilizada ("apalancada"): la validación es del mismo tenant/cliente
        // pero pertenece a OTRO trámite (aquí solo se referencia). No es un error: es la misma fila de
        // validación y su bitácora es la real; se marca para que la UI lo explique. La bitácora no
        // contiene PII ni secretos (ya saneada), por lo que exponerla dentro del mismo tenant es seguro.
        var referenciada = v.ProcedureInstanceId != instanceId;

        var events = await repo.ListIdentityAuditByValidationAsync(validationId, ct);
        var dtos = IdentityAuditEventMapper.ToDtos(events);
        await IdentidadVencidaHitos.AgregarABitacoraAsync(repo, dtos, v, ct);

        return (new IdentityAuditResponse(validationId, dtos, referenciada), null);
    }
}
