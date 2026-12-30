using System.Globalization;
using System.Text.RegularExpressions;
using Flit.Queries.Domain.Time;
using Flit.Tramites.Domain.Entities;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>Bug #15224 — vista de soporte «FLIT y Verify» de una validación. Solo para Super Admin.</summary>
public sealed record IdentitySoporteDto(IdentitySoporteDiagnosticoDto Diagnostico, IReadOnlyList<IdentitySoportePasoDto> Pasos);

/// <summary><c>Tono</c>: ok | info | atencion | fallo. <c>Acciones</c>: ver <see cref="IdentitySoporteAcciones"/>.</summary>
public sealed record IdentitySoporteDiagnosticoDto(
    string Titulo,
    string Explicacion,
    string Responsable,
    string Tono,
    IReadOnlyList<string> Acciones);

/// <summary>Un paso (o varios iguales seguidos). <c>Estado</c>: bien | esperando | atencion | fallo.</summary>
public sealed record IdentitySoportePasoDto(
    DateTimeOffset Desde,
    DateTimeOffset Hasta,
    int Veces,
    string Quien,
    string Descripcion,
    string Estado,
    string? DetalleTecnico);

public static class IdentitySoporteAcciones
{
    public const string EnviarEnlace = "enviar_enlace";
    public const string ActivarManual = "activar_manual";
    public const string RegenerarManual = "regenerar_manual";
    public const string ActualizarEstado = "actualizar_estado";
}

/// <summary>
/// Traduce la bitácora cruda a textos de soporte (un solo mapeador para la pantalla y el PDF). Decide por etapa, resultado y
/// estado del proveedor; el mensaje guardado solo desempata. Ningún texto lleva ids de usuario ni jerga técnica: los códigos
/// quedan en <c>DetalleTecnico</c>.
/// </summary>
public static class IdentitySoporteMapper
{
    public const string FlitEnvio = "FLIT envió a Verify";
    public const string FlitPregunto = "FLIT preguntó a Verify";
    public const string VerifyRespondio = "Verify respondió";
    public const string VerifyAviso = "Verify avisó";
    public const string DentroDeFlit = "Dentro de FLIT";

    public const string Bien = "bien";
    public const string Esperando = "esperando";
    public const string Atencion = "atencion";
    public const string Fallo = "fallo";

    public const string SinDescripcion = "Paso sin descripción.";

    private const string VenceEnProveedor = "validation.expired";

    /// <summary>Colombia no tiene horario de verano.</summary>

    private static readonly TimeSpan UnionDeAviso = TimeSpan.FromSeconds(5);

    private static readonly Regex Conteo = new(@"conteo=(\d+)/(\d+)", RegexOptions.Compiled);
    private static readonly Regex CorreoAnterior = new(@"correo_anterior=([^;]+)", RegexOptions.Compiled);
    private static readonly Regex CorreoNuevo = new(@"correo_nuevo=([^;]+)", RegexOptions.Compiled);

    public static IdentitySoporteDto Crear(
        ProcedureInstanceBiometricValidation validacion, IReadOnlyList<IdentityValidationAuditEvent> eventos)
    {
        ArgumentNullException.ThrowIfNull(validacion);
        ArgumentNullException.ThrowIfNull(eventos);
        var orden = eventos.OrderBy(e => e.OccurredAt).ToList();
        return new IdentitySoporteDto(Diagnosticar(validacion, orden), Pasos(orden));
    }

    // ── Pasos ────────────────────────────────────────────────────────────────

    private static List<IdentitySoportePasoDto> Pasos(List<IdentityValidationAuditEvent> eventos)
    {
        var salida = new List<IdentitySoportePasoDto>(eventos.Count);
        var claves = new List<string?>(eventos.Count);
        for (var i = 0; i < eventos.Count; i++)
        {
            var e = eventos[i];
            // La llegada del aviso se une al paso que dice qué traía.
            if (EsLlegada(e) && i + 1 < eventos.Count && EsAviso(eventos[i + 1].Stage) && !EsLlegada(eventos[i + 1])
                && eventos[i + 1].OccurredAt - e.OccurredAt <= UnionDeAviso)
                continue;

            var (quien, descripcion, estado) = Describir(e);
            var clave = SePuedeUnir(e)
                ? string.Join('|', e.OccurredAt.ToOffset(ColombiaTime.Offset).Date.ToString("O", CultureInfo.InvariantCulture),
                    e.Stage, e.Outcome, e.ProviderStatus, e.ErrorType, descripcion)
                : null;

            if (clave is not null && claves.Count > 0 && claves[^1] == clave)
            {
                salida[^1] = salida[^1] with { Hasta = e.OccurredAt, Veces = salida[^1].Veces + 1 };
                continue;
            }

            salida.Add(new IdentitySoportePasoDto(e.OccurredAt, e.OccurredAt, 1, quien, descripcion, estado, DetalleTecnico(e)));
            claves.Add(clave);
        }

        salida.Reverse();
        return salida;
    }

    private static bool EsLlegada(IdentityValidationAuditEvent e) =>
        e.Stage == IdentityValidationAuditStages.WebhookReceived && e.Outcome == IdentityValidationAuditOutcomes.Received;

    private static bool EsAviso(string stage) => stage.StartsWith("webhook_", StringComparison.Ordinal);

    /// <summary>Envíos, decisiones y acciones de personas nunca se unen.</summary>
    private static bool SePuedeUnir(IdentityValidationAuditEvent e) => e.Stage switch
    {
        IdentityValidationAuditStages.SendError
            or IdentityValidationAuditStages.WebhookReceived
            or IdentityValidationAuditStages.WebhookNotVerifiable
            or IdentityValidationAuditStages.WebhookSignatureInvalid
            or IdentityValidationAuditStages.WebhookIgnoradoManual
            // Abrir el detalle pide cada foto: seis filas iguales por cada visita no dicen nada más que una.
            or IdentityValidationAuditStages.ManualImagenesConsultadas => true,
        IdentityValidationAuditStages.Reconcile => e.Outcome is not (IdentityValidationAuditOutcomes.Approved
            or IdentityValidationAuditOutcomes.Rejected or IdentityValidationAuditOutcomes.Expired),
        _ => false,
    };

    private static string DetalleTecnico(IdentityValidationAuditEvent e) =>
        string.Join(" · ", new[]
        {
            e.Stage,
            e.Outcome,
            e.HttpStatus is { } http ? $"HTTP {http.ToString(CultureInfo.InvariantCulture)}" : null,
            e.ProviderStatus,
        }.Where(x => !string.IsNullOrWhiteSpace(x)));

    private static (string Quien, string Descripcion, string Estado) Describir(IdentityValidationAuditEvent e)
    {
        var quien = Quien(e);
        var (descripcion, estado) = Texto(e);
        return (quien, descripcion, estado);
    }

    private static string Quien(IdentityValidationAuditEvent e) => e.Stage switch
    {
        IdentityValidationAuditStages.Send or IdentityValidationAuditStages.Resend
            or IdentityValidationAuditStages.SendError => FlitEnvio,
        IdentityValidationAuditStages.SendResponse => VerifyRespondio,
        IdentityValidationAuditStages.WebhookReceived or IdentityValidationAuditStages.WebhookNotVerifiable
            or IdentityValidationAuditStages.WebhookSignatureInvalid or IdentityValidationAuditStages.WebhookApplied
            or IdentityValidationAuditStages.WebhookIgnoradoManual => VerifyAviso,
        IdentityValidationAuditStages.Reconcile or IdentityValidationAuditStages.KyverumRecuperado => FlitPregunto,
        IdentityValidationAuditStages.KyverumCanceladoPorManual
            when e.Outcome == IdentityValidationAuditOutcomes.Error || Dice(e, "canceló la validación") => FlitEnvio,
        _ => DentroDeFlit,
    };

    private static (string Descripcion, string Estado) Texto(IdentityValidationAuditEvent e)
    {
        if (string.Equals(e.ProviderStatus, VenceEnProveedor, StringComparison.OrdinalIgnoreCase))
            return ("Verify avisó que el enlace venció o se canceló.", Atencion);

        switch (e.Stage)
        {
            case IdentityValidationAuditStages.Send:
                return Dice(e, "Enviando")
                    ? ("FLIT pidió a Verify crear la validación.", Bien)
                    : ("FLIT creó la validación y envió el enlace.", Bien);
            case IdentityValidationAuditStages.SendResponse:
                return ("Verify creó la validación. La persona ya puede hacerla.", Bien);
            case IdentityValidationAuditStages.SendError:
                return EsEnvioTransitorio(e)
                    ? ("Verify no respondió; FLIT lo vuelve a intentar.", Fallo)
                    : ("No se pudo crear la validación en Verify; no se reintenta.", Fallo);
            case IdentityValidationAuditStages.WebhookReceived:
                return TextoDeAviso(e);
            case IdentityValidationAuditStages.WebhookNotVerifiable:
                return e.Outcome == IdentityValidationAuditOutcomes.SecretMissing
                    ? ("FLIT no tiene la clave para comprobar el aviso.", Fallo)
                    : ("FLIT no pudo leer la clave.", Fallo);
            case IdentityValidationAuditStages.WebhookSignatureInvalid:
                return ("El aviso no pasó la comprobación de seguridad y se descartó.", Fallo);
            case IdentityValidationAuditStages.WebhookApplied:
                if (e.ProviderStatus == IdentityAuditEventMapper.EventoReabierta)
                    return ("La persona pidió reintentar: intentos en cero.", Esperando);
                return e.Outcome switch
                {
                    IdentityValidationAuditOutcomes.Approved => ("Verify aprobó la identidad.", Bien),
                    IdentityValidationAuditOutcomes.Rejected => ("Rechazada: se agotaron los intentos.", Atencion),
                    BiometricEstados.EnProceso => ("Se reabrió la validación.", Esperando),
                    _ => (SinDescripcion, Atencion),
                };
            case IdentityValidationAuditStages.Reconcile:
                return TextoDeConsulta(e);
            case IdentityValidationAuditStages.Expired:
                if (Dice(e, "iniciar una validación nueva"))
                    return ("Se cerró porque se inició una nueva.", Atencion);
                return Dice(e, "el trámite está")
                    ? ("Se cerró porque el trámite ya no está activo.", Atencion)
                    : ("El enlace venció.", Atencion);
            case IdentityValidationAuditStages.RoundRejected:
                return ("Ronda cerrada: usó todos los intentos.", Atencion);
            case IdentityValidationAuditStages.RoundReissued:
                return ("Ronda nueva: se envió otro enlace.", Bien);
            case IdentityValidationAuditStages.RoundExhausted:
                return ("No quedan rondas: el rechazo es final.", Atencion);
            case IdentityValidationAuditStages.ContactEdited:
                return (TextoDeCorreo(e), Bien);
            case IdentityValidationAuditStages.Resend:
                return ("Se pidió reenviar el enlace.", Bien);
            case IdentityValidationAuditStages.ManualActivado:
                return ("Se activó la validación manual.", Bien);
            case IdentityValidationAuditStages.KyverumCanceladoPorManual:
                if (e.Outcome == IdentityValidationAuditOutcomes.Error)
                    return ("No se pudo anular en Verify; no se activó la validación manual.", Fallo);
                return Dice(e, "canceló la validación")
                    ? ("Se anuló la validación en Verify.", Bien)
                    : ("FLIT dejó de tomar la verificación de Verify.", Bien);
            case IdentityValidationAuditStages.ManualConsentimiento:
                return ("La persona aceptó el consentimiento.", Bien);
            case IdentityValidationAuditStages.ManualCapturaRecibida:
                return ("Envió fotos y firma; falta revisión.", Esperando);
            case IdentityValidationAuditStages.ManualEnlaceRegenerado:
                return ("Enlace manual nuevo.", Bien);
            case IdentityValidationAuditStages.ManualEnlaceCopiado:
                return ("Se copió el enlace.", Bien);
            case IdentityValidationAuditStages.ManualCorreoFallido:
                return ("No salió el correo con el enlace.", Fallo);
            case IdentityValidationAuditStages.ManualImagenesConsultadas:
                return ("Se consultaron las imágenes.", Bien);
            case IdentityValidationAuditStages.ManualAprobado:
                return ("Aprobada en revisión.", Bien);
            case IdentityValidationAuditStages.ManualRechazado:
                return ("Rechazada en revisión: se envió enlace nuevo.", Atencion);
            case IdentityValidationAuditStages.WebhookIgnoradoManual:
                return ("Verify avisó, pero la validación ya es manual: se ignoró.", Bien);
            case IdentityValidationAuditStages.VencidaPorAdmin:
                return ("Un administrador venció la identidad.", Atencion);
            case IdentityValidationAuditStages.KyverumRecuperado:
                return ("Se recuperó la aprobación: la persona había terminado antes del flujo manual.", Bien);
            default:
                return (SinDescripcion, Atencion);
        }
    }

    private static (string, string) TextoDeAviso(IdentityValidationAuditEvent e)
    {
        switch (e.Outcome)
        {
            case IdentityValidationAuditOutcomes.NotFound:
                return ("Llegó un aviso de una validación que FLIT no encuentra.", Atencion);
            case "cuerpo_invalido":
                return ("Llegó un aviso vacío o ilegible.", Fallo);
            case IdentityValidationAuditOutcomes.TramiteInactivo:
                return ("El trámite está anulado o revocado: no se aplica el resultado.", Atencion);
        }

        if (e.ProviderStatus == KyverumWebhookHandler.EventoSolicitudRevision)
            return ("La persona agotó sus intentos y pide otra oportunidad.", Atencion);
        if (Dice(e, "ya no es la vigente"))
            return ("Llegó una solicitud de una validación anterior; sin efecto.", Bien);
        if (e.ProviderStatus == IdentityAuditEventMapper.EventoReabierta)
            return ("Pidió reintentar, pero no se aplicó.", Atencion);

        if (e.Outcome == IdentityValidationAuditOutcomes.Pending)
        {
            if (Dice(e, "ya contado"))
                return ("Verify repitió un aviso; no se contó de nuevo.", Bien);
            if (Dice(e, "sin clave"))
                return ("El aviso llegó incompleto; FLIT consultó el estado.", Atencion);
            var m = e.Detail is null ? null : Conteo.Match(e.Detail);
            if (m is { Success: true })
                return ($"La persona falló un intento ({m.Groups[1].Value} de {m.Groups[2].Value}).", Atencion);
        }

        return e.Outcome == IdentityValidationAuditOutcomes.Received
            ? ("Llegó un aviso de Verify.", Bien)
            : (SinDescripcion, Atencion);
    }

    private static (string, string) TextoDeConsulta(IdentityValidationAuditEvent e)
    {
        if (e.Outcome == IdentityValidationAuditOutcomes.Error)
            return EsFalloAlGuardar(e)
                ? ("Verify respondió, pero FLIT no pudo guardar el resultado.", Fallo)
                : ("FLIT no pudo consultar a Verify.", Fallo);
        if (Dice(e, "no está aprobada"))
            return ("La validación anulada no está aprobada; nada cambió.", Atencion);
        switch (e.Outcome)
        {
            case IdentityValidationAuditOutcomes.Approved:
                return ("FLIT consultó: aprobada.", Bien);
            case IdentityValidationAuditOutcomes.Rejected:
                return ("FLIT consultó: rechazada.", Atencion);
            case IdentityValidationAuditOutcomes.Expired:
                return ("FLIT consultó: vencida.", Atencion);
            case BiometricEstados.EnProceso or BiometricEstados.Enviado
                when e.ProviderStatus is "rechazado" or "rechazado_intento":
                return ("El último intento no pasó; quedan intentos y FLIT sigue esperando.", Atencion);
            case IdentityValidationAuditOutcomes.Pending or BiometricEstados.EnProceso or BiometricEstados.Enviado:
                return ("FLIT consultó: la persona aún no termina.", Esperando);
            default:
                return (SinDescripcion, Atencion);
        }
    }

    private static string TextoDeCorreo(IdentityValidationAuditEvent e)
    {
        var antes = e.Detail is null ? null : CorreoAnterior.Match(e.Detail);
        var despues = e.Detail is null ? null : CorreoNuevo.Match(e.Detail);
        return antes is { Success: true } && despues is { Success: true }
            ? $"Se cambió el correo de {antes.Groups[1].Value.Trim()} a {despues.Groups[1].Value.Trim()}."
            : e.Detail?.Contains("nombre_nuevo=", StringComparison.Ordinal) == true
                ? "Se corrigió el nombre."
                : "Se cambió el correo.";
    }

    private static bool Dice(IdentityValidationAuditEvent e, string fragmento) =>
        e.Message?.Contains(fragmento, StringComparison.OrdinalIgnoreCase) == true;

    private static bool EsEnvioTransitorio(IdentityValidationAuditEvent e) =>
        e.HttpStatus == 503 || (e.HttpStatus is null && Dice(e, "transitorio"));

    private static bool EsFalloAlGuardar(IdentityValidationAuditEvent e) =>
        e.Stage == IdentityValidationAuditStages.Reconcile && e.Outcome == IdentityValidationAuditOutcomes.Error
        && (e.HttpStatus == 500 || Dice(e, "al guardar"));

    // ── Diagnóstico ──────────────────────────────────────────────────────────

    /// <summary>Gana la primera regla. Una falla queda superada si después el mismo paso salió bien.</summary>
    private static IdentitySoporteDiagnosticoDto Diagnosticar(
        ProcedureInstanceBiometricValidation v, List<IdentityValidationAuditEvent> eventos)
    {
        if (v.Status == BiometricEstados.Aprobado && v.ExpiredManuallyAt is not null)
            return Dx("Identidad vencida por un administrador",
                "Ya no sirve para trámites nuevos. Envía un enlace nuevo o activa la validación manual.",
                "Sin responsable", Atencion, Activar(v));

        if (v.Status == BiometricEstados.Aprobado)
            return Dx("Identidad aprobada", "No hay nada que hacer.", "Sin responsable", "ok");

        // Última falla que cumple la condición y que no tiene un éxito posterior.
        bool Vigente(Func<IdentityValidationAuditEvent, bool> falla, Func<IdentityValidationAuditEvent, bool> exito)
        {
            var i = eventos.FindLastIndex(e => falla(e));
            return i >= 0 && !eventos.Skip(i + 1).Any(exito);
        }

        if (Vigente(EsFalloAlGuardar, ConsultaOResultado))
            return Dx("No se guardó el resultado",
                "Verify respondió, pero FLIT no pudo guardarlo. Escala el caso a desarrollo.", "FLIT", Fallo);

        if (Vigente(e => e.Stage == IdentityValidationAuditStages.WebhookNotVerifiable, ConsultaOResultado))
            return Dx("FLIT no puede comprobar avisos",
                "Falta la clave o no se pudo leer. Escala el caso a desarrollo.", "FLIT", Fallo);

        if (Vigente(e => e.Stage == IdentityValidationAuditStages.WebhookSignatureInvalid, ConsultaOResultado))
            return Dx("Aviso descartado por seguridad", "Actualiza el estado para confirmar qué pasó en Verify.",
                "Por confirmar", Fallo, IdentitySoporteAcciones.ActualizarEstado);

        if (Vigente(
                e => e.Stage == IdentityValidationAuditStages.KyverumCanceladoPorManual
                    && e.Outcome == IdentityValidationAuditOutcomes.Error,
                e => e.Stage == IdentityValidationAuditStages.ManualActivado
                    || (e.Stage == IdentityValidationAuditStages.KyverumCanceladoPorManual
                        && e.Outcome == IdentityValidationAuditOutcomes.Ok)))
            return Dx("No se activó el manual", "No se pudo anular en Verify. Intenta activarlo de nuevo.",
                "Por confirmar", Fallo, Activar(v));

        var envio = eventos.FindLastIndex(e => e.Stage == IdentityValidationAuditStages.SendError);
        if (envio >= 0 && !eventos.Skip(envio + 1).Any(EnvioExitoso))
        {
            return EsEnvioTransitorio(eventos[envio])
                ? Dx("No se creó la validación", "Verify no respondió. Espera: FLIT lo vuelve a intentar.",
                    "Verify o la conexión", Fallo)
                : Dx("No se creó la validación", "Revisa los datos de la persona y escala el caso.", "Por confirmar", Fallo);
        }

        var consultas = eventos.Where(e => e.Stage is IdentityValidationAuditStages.Reconcile
            or IdentityValidationAuditStages.WebhookApplied).Reverse().Take(2).ToList();
        if (consultas.Count == 2 && consultas.All(e => e.Outcome == IdentityValidationAuditOutcomes.Error))
            return Dx("No hay respuesta de Verify", "Fallaron las últimas consultas. Actualiza el estado.",
                "Verify o la conexión", Fallo, IdentitySoporteAcciones.ActualizarEstado);

        if (Vigente(
                e => e.Stage == IdentityValidationAuditStages.ManualCorreoFallido,
                e => e.Stage is IdentityValidationAuditStages.ManualEnlaceRegenerado
                    or IdentityValidationAuditStages.ManualEnlaceCopiado
                    or IdentityValidationAuditStages.ManualCapturaRecibida
                    or IdentityValidationAuditStages.ManualAprobado))
            return Dx("El enlace no salió por correo", "Genera un enlace nuevo y revisa el correo de la persona.",
                "FLIT", Fallo, IdentitySoporteAcciones.RegenerarManual);

        if (v.CongeladaPorTramite || eventos.Any(e => e.Outcome == IdentityValidationAuditOutcomes.TramiteInactivo))
            return Dx("El trámite ya no está activo", "Está anulado o revocado: no se aplican resultados.", "Nadie", "info");

        if (Vigente(e => e.ProviderStatus == KyverumWebhookHandler.EventoSolicitudRevision, EnvioExitoso))
            return Dx("Pide otra oportunidad", "Agotó sus intentos. Decide si se le envía otro enlace.",
                "La empresa o FLIT", Atencion, [IdentitySoporteAcciones.EnviarEnlace, .. Activar(v)]);

        var sinRondas = Vigente(e => e.Stage == IdentityValidationAuditStages.RoundExhausted, EnvioExitoso);
        if (v.Status == BiometricEstados.Rechazado || sinRondas)
        {
            return sinRondas
                ? Dx("Intentos agotados", "No quedan rondas: el rechazo es final.", "La persona", Atencion)
                : Dx("Intentos agotados", "Si la persona quiere reintentar, envíale otro enlace.", "La persona", Atencion,
                    IdentitySoporteAcciones.EnviarEnlace);
        }

        if (v.Status == BiometricEstados.PendienteRevisionManual)
            return Dx("Falta la revisión", "La persona ya envió fotos y firma.", "FLIT", Atencion);

        var cierre = eventos.LastOrDefault(e =>
            e.Stage == IdentityValidationAuditStages.Expired
            || string.Equals(e.ProviderStatus, VenceEnProveedor, StringComparison.OrdinalIgnoreCase)
            || (e.Stage == IdentityValidationAuditStages.Reconcile && e.Outcome == IdentityValidationAuditOutcomes.Expired));
        if (cierre is not null && !eventos.SkipWhile(e => e != cierre).Skip(1).Any(EnvioExitoso))
        {
            if (cierre.Stage == IdentityValidationAuditStages.Expired && Texto(cierre).Descripcion == "El enlace venció.")
                return Dx("No usó el enlace a tiempo", "Envíale otro enlace.", "La persona", Atencion,
                    IdentitySoporteAcciones.EnviarEnlace);
            if (cierre.Stage != IdentityValidationAuditStages.Expired)
                return Dx("El enlace venció o se canceló", "Envía otro enlace o activa la validación manual.",
                    "Sin determinar con estos datos", Atencion, [IdentitySoporteAcciones.EnviarEnlace, .. Activar(v)]);
        }

        if (v.Status is BiometricEstados.Enviado or BiometricEstados.EnProceso or BiometricEstados.PendienteEnvio
            or BiometricEstados.ManualActivo)
            return Dx("Esperando a la persona", "Confirma que le llegó el enlace.", "La persona", "info");

        return Dx("No se ve ninguna falla", "No hay errores en los pasos registrados.", "Sin responsable", "info");
    }

    private static bool ConsultaOResultado(IdentityValidationAuditEvent e) =>
        e.Stage == IdentityValidationAuditStages.WebhookApplied
        || (e.Stage == IdentityValidationAuditStages.Reconcile && e.Outcome != IdentityValidationAuditOutcomes.Error);

    /// <summary>El «pedí crear» previo al envío no cuenta como éxito.</summary>
    private static bool EnvioExitoso(IdentityValidationAuditEvent e) =>
        e.Stage is IdentityValidationAuditStages.SendResponse or IdentityValidationAuditStages.Resend
            or IdentityValidationAuditStages.RoundReissued or IdentityValidationAuditStages.ManualActivado
        || (e.Stage == IdentityValidationAuditStages.Send && !Dice(e, "Enviando"));

    private static string[] Activar(ProcedureInstanceBiometricValidation v) =>
        string.Equals(v.Provider, BiometricProviders.Manual, StringComparison.OrdinalIgnoreCase)
            ? []
            : [IdentitySoporteAcciones.ActivarManual];

    private static IdentitySoporteDiagnosticoDto Dx(
        string titulo, string explicacion, string responsable, string tono, params string[] acciones) =>
        // Sin nadie a cargo no se muestra la línea «Responsable»: leída con la identidad aprobada, parecía que faltaba alguien.
        new(titulo, explicacion, responsable is "Sin responsable" or "Nadie" ? string.Empty : responsable, tono, acciones);
}
