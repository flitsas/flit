using System.Text.RegularExpressions;

namespace Flit.Diagnostico.Api.Modulos.Reportes.Tracking;

/// <summary>
/// El usuario nunca ve la tecnología: el TEXTO LIBRE del PDF de seguimiento (descripciones, motivos, causales) no nombra al
/// proveedor, el modo manual de una validación, el simulador, la migración, el programador de trabajos ni la plataforma de
/// correo. Las frases se reescriben a un equivalente neutro en español.
/// <para>
/// Adaptado de <c>TrackingPdfSaneo</c> de core-api (<c>services/core-api/src/Flit.Tramites.Application/…/Tracking/</c>): este
/// servicio no referencia core-api, así que la lógica se porta aquí. Todas las expresiones llevan límite de palabra (<c>\b</c>):
/// «Manualidades», «Proveedora» o «inmigración» quedan intactos; la mayúscula inicial se conserva solo al comenzar una oración.
/// NO se aplica a nombres de personas ni de compañías, números de comparendo ni placas. «SIMIT» (el registro nacional) se conserva.
/// </para>
/// <para>Portado de core-comparendos (<c>Infraestructura/Pdf/Seguimiento/SeguimientoSaneo.cs</c>, Feature B) a core-diagnostico (vía core-ict, Feature B Oleada 5) sin referenciar esos servicios: si se corrige aquí, revisar también allá.</para>
/// </summary>
internal static partial class PdfSaneo
{
    /// <summary>Palabras que NUNCA deben salir en el texto libre del PDF (para las pruebas y para quien revise).</summary>
    public static readonly string[] PalabrasProhibidas =
    [
        "kyverum", "manual", "proveedor", "simulad", "migraci", "migrad", "scheduler", "worker", "webhook", "outbox", "polling", "retry",
        "timeout", "json", "http", "smtp", "queue", "anthropic", "prompt", "llm", "stack",
    ];

    public static string? Limpio(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return texto;

        var t = Reemplazar(Kyverum(), texto, "la validación", protegerNombres: false);
        t = Reemplazar(RevisionManual(), t, "revisión");
        t = Reemplazar(FlujoManual(), t, "flujo de revisión");
        t = Reemplazar(Manualmente(), t, "en revisión");
        t = Reemplazar(Manual(), t, "de revisión");
        t = Reemplazar(Proveedor(), t, "servicio externo");
        t = Reemplazar(Simulado(), t, "de prueba");
        t = Reemplazar(Migracion(), t, "histórico");
        return Jerga(t);
    }

    /// <summary>Jerga interna (procesos, colas, protocolos, la plataforma de correo) que la gestora no debe ver.</summary>
    private static string Jerga(string texto)
    {
        var t = Reemplazar(PrefijoWorker(), texto, "");
        t = Reemplazar(Scheduler(), t, "automático");
        t = Reemplazar(Smtp(), t, "correo");
        t = Reemplazar(Worker(), t, "proceso");
        t = Reemplazar(Webhook(), t, "notificación");
        t = Reemplazar(Cola(), t, "proceso");
        t = Reemplazar(Outbox(), t, "envío");
        t = Reemplazar(Polling(), t, "sondeo");
        t = Reemplazar(Retry(), t, "reintento");
        t = Reemplazar(Timeout(), t, "tiempo de espera");
        t = Http().Replace(t, m => (ComienzaOracion(t, m.Index) && char.IsUpper(m.Value[0]) ? "Código " : "código ") + m.Groups[1].Value);
        t = Reemplazar(Json(), t, "datos");
        t = Reemplazar(Api(), t, "consulta automática");
        t = Reemplazar(Modelo(), t, "servicio", protegerNombres: false);
        t = Reemplazar(Stack(), t, "detalle").Trim();
        return t.Length > 0 && char.IsUpper(texto.TrimStart()[0]) && char.IsLower(t[0]) ? char.ToUpperInvariant(t[0]) + t[1..] : t;
    }

    /// <summary>
    /// Reemplaza; la mayúscula inicial solo se conserva al comenzar una oración. Con <paramref name="protegerNombres"/> una palabra
    /// escrita como nombre propio (Mayúscula inicial y minúsculas, a mitad de oración: «Distribuidora Proveedores del Norte»,
    /// «Manuel Proveedor», «Jobs») NO se toca: una razón social o un apellido no se reescribe. LÍMITE conocido: un movimiento que
    /// nombre la tecnología con Mayúscula inicial a mitad de oración («Respuesta de Webhook») no se sanea; las marcas
    /// (Kyverum, Anthropic) y las siglas en mayúsculas (SMTP, API, JSON) sí.
    /// </summary>
    private static string Reemplazar(Regex regex, string texto, string reemplazo, bool protegerNombres = true) =>
        regex.Replace(texto, m =>
        {
            var empieza = ComienzaOracion(texto, m.Index);
            if (protegerNombres && !empieza && EsNombrePropio(m.Value))
                return m.Value;
            return reemplazo.Length > 0 && char.IsUpper(m.Value[0]) && empieza
                ? char.ToUpperInvariant(reemplazo[0]) + reemplazo[1..]
                : reemplazo;
        });

    private static bool EsNombrePropio(string palabra) =>
        palabra.Length > 1 && char.IsUpper(palabra[0]) && palabra.Skip(1).Any(char.IsLower) && !palabra.Contains(' ', StringComparison.Ordinal);

    private static bool ComienzaOracion(string texto, int indice)
    {
        for (var i = indice - 1; i >= 0; i--)
        {
            if (char.IsWhiteSpace(texto[i]))
                continue;
            return texto[i] is '.' or '!' or '?' or ':' or ';' or '—' or '-';
        }

        return true;
    }

    [GeneratedRegex(@"\bworker:\s*", RegexOptions.IgnoreCase)]
    private static partial Regex PrefijoWorker();

    [GeneratedRegex(@"\bscheduler\b", RegexOptions.IgnoreCase)]
    private static partial Regex Scheduler();

    [GeneratedRegex(@"\bsmtp\b", RegexOptions.IgnoreCase)]
    private static partial Regex Smtp();

    [GeneratedRegex(@"\bworkers?\b", RegexOptions.IgnoreCase)]
    private static partial Regex Worker();

    [GeneratedRegex(@"\bwebhooks?\b", RegexOptions.IgnoreCase)]
    private static partial Regex Webhook();

    // «job(s)» NO se sanea: es un apellido real («Jobs») y casi no aparece en estas descripciones.
    [GeneratedRegex(@"\bqueues?\b", RegexOptions.IgnoreCase)]
    private static partial Regex Cola();

    [GeneratedRegex(@"\boutbox\b", RegexOptions.IgnoreCase)]
    private static partial Regex Outbox();

    [GeneratedRegex(@"\bpolling\b", RegexOptions.IgnoreCase)]
    private static partial Regex Polling();

    [GeneratedRegex(@"\bretry\b", RegexOptions.IgnoreCase)]
    private static partial Regex Retry();

    [GeneratedRegex(@"\btimeout\b", RegexOptions.IgnoreCase)]
    private static partial Regex Timeout();

    // Solo «HTTP 500» (código de estado): una URL o un «http» suelto no se tocan.
    [GeneratedRegex(@"\bhttp\s+(\d{3})\b", RegexOptions.IgnoreCase)]
    private static partial Regex Http();

    [GeneratedRegex(@"\bjson\b", RegexOptions.IgnoreCase)]
    private static partial Regex Json();

    [GeneratedRegex(@"\bapi\b", RegexOptions.IgnoreCase)]
    private static partial Regex Api();

    [GeneratedRegex(@"\b(prompt|llm|anthropic)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Modelo();

    [GeneratedRegex(@"\bstack( ?trace)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex Stack();

    [GeneratedRegex(@"\bkyverum\b", RegexOptions.IgnoreCase)]
    private static partial Regex Kyverum();

    [GeneratedRegex(@"\brevisi[oó]n manual\b", RegexOptions.IgnoreCase)]
    private static partial Regex RevisionManual();

    [GeneratedRegex(@"\bflujo manual\b", RegexOptions.IgnoreCase)]
    private static partial Regex FlujoManual();

    [GeneratedRegex(@"\bmanualmente\b", RegexOptions.IgnoreCase)]
    private static partial Regex Manualmente();

    [GeneratedRegex(@"\bmanual(es)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex Manual();

    [GeneratedRegex(@"\bproveedor(es)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex Proveedor();

    [GeneratedRegex(@"\b(simulad[oa]s?|mock)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Simulado();

    [GeneratedRegex(@"\b(migraci[oó]n(es)?|migrad[oa]s?|migration(_v1)?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Migracion();
}
