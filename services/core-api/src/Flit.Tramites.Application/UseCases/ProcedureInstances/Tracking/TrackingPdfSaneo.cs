using System.Text.RegularExpressions;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking;

/// <summary>
/// Épica #14781 — regla «el usuario nunca ve cómo se validó»: el TEXTO LIBRE del PDF de tracking (descripción, etiqueta,
/// motivo/causa) no nombra al proveedor, el flujo manual, el modo simulado ni la migración. Las frases se reescriben a un
/// equivalente neutro en español.
/// <para>
/// NO se aplica a datos de personas reales (nombres, compañías, documentos), radicado, placa, OT ni fechas: un documento
/// que sirve de evidencia no puede alterar un nombre. Todas las expresiones llevan límite de palabra (<c>\b</c>), de modo
/// que «Manualidades», «Proveedora» o «inmigración» quedan intactos; la mayúscula inicial se conserva solo al comienzo
/// del texto o de una oración.
/// </para>
/// </summary>
public static partial class TrackingPdfSaneo
{
    /// <summary>Palabras que NUNCA deben salir en el texto libre del PDF (para las pruebas y para quien revise).</summary>
    public static readonly string[] PalabrasProhibidas =
    [
        "kyverum", "manual", "proveedor", "simulad", "migraci", "migrad",
        // Jerga interna de la bitácora de identidad.
        "worker", "webhook", "outbox", "polling", "retry", "timeout", "json", "http", "on-demand", "redelivery",
    ];

    public static string? Limpio(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return texto;

        var t = Reemplazar(Kyverum(), texto, "la validación");
        t = Reemplazar(RevisionManual(), t, "revisión");
        t = Reemplazar(FlujoManual(), t, "flujo de revisión");
        t = Reemplazar(Manualmente(), t, "en revisión");
        t = Reemplazar(Manual(), t, "de revisión");
        t = Reemplazar(Proveedor(), t, "servicio de identidad");
        t = Reemplazar(Simulado(), t, "de prueba");
        t = Reemplazar(Migracion(), t, "histórico");
        return Jerga(t);
    }

    /// <summary>Jerga interna (procesos, colas, protocolos) que el usuario no debe ver en la bitácora.</summary>
    private static string Jerga(string texto)
    {
        var t = Reemplazar(PrefijoWorker(), texto, "");
        t = Reemplazar(Worker(), t, "proceso");
        t = Reemplazar(Webhook(), t, "notificación");
        t = Reemplazar(Redelivery(), t, "reenvío");
        t = Reemplazar(OnDemand(), t, "a demanda");
        t = Reemplazar(ColaOJob(), t, "proceso");
        t = Reemplazar(Outbox(), t, "envío");
        t = Reemplazar(Polling(), t, "sondeo");
        t = Reemplazar(Retry(), t, "reintento");
        t = Reemplazar(Timeout(), t, "tiempo de espera");
        t = Http().Replace(t, m =>
            (ComienzaOracion(t, m.Index) && char.IsUpper(m.Value[0]) ? "Código " : "código ") + m.Groups[1].Value);
        t = Reemplazar(Json(), t, "datos");
        t = Reemplazar(Stack(), t, "detalle").Trim();
        // Si se quitó un prefijo («Worker: …») el texto sigue empezando como oración.
        return t.Length > 0 && char.IsUpper(texto.TrimStart()[0]) && char.IsLower(t[0])
            ? char.ToUpperInvariant(t[0]) + t[1..]
            : t;
    }

    /// <summary>Reemplaza; la mayúscula inicial solo se conserva al comienzo del texto o de una oración.</summary>
    private static string Reemplazar(Regex regex, string texto, string reemplazo) =>
        regex.Replace(texto, m =>
            reemplazo.Length > 0 && char.IsUpper(m.Value[0]) && ComienzaOracion(texto, m.Index)
                ? char.ToUpperInvariant(reemplazo[0]) + reemplazo[1..]
                : reemplazo);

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

    [GeneratedRegex(@"\bworkers?\b", RegexOptions.IgnoreCase)]
    private static partial Regex Worker();

    [GeneratedRegex(@"\bwebhooks?\b", RegexOptions.IgnoreCase)]
    private static partial Regex Webhook();

    [GeneratedRegex(@"\bredelivery\b", RegexOptions.IgnoreCase)]
    private static partial Regex Redelivery();

    [GeneratedRegex(@"\bon-demand\b", RegexOptions.IgnoreCase)]
    private static partial Regex OnDemand();

    [GeneratedRegex(@"\b(queue|job)s?\b", RegexOptions.IgnoreCase)]
    private static partial Regex ColaOJob();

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
