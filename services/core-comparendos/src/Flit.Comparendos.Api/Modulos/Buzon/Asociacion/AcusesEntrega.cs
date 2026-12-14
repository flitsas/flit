using System.Text.RegularExpressions;

namespace Flit.Comparendos.Api.Modulos.Buzon.Asociacion;

/// <summary>
/// Ronda 7: lectura determinista (sin IA) de los acuses de entrega: rebotes (no entrega) y confirmaciones de entrega o
/// lectura. Solo texto: qué tipo es, a quién no se entregó y un motivo corto sin direcciones.
/// </summary>
public static partial class AcusesEntrega
{
    private static readonly string[] SenalesRebote =
    [
        "undeliverable", "undelivered", "failure notice", "delivery status notification (failure)", "mail delivery failed",
        "mail delivery subsystem", "delivery has failed", "returned mail", "could not be delivered", "couldn't be delivered",
        "no se puede entregar", "no se pudo entregar", "no entregado", "error en la entrega", "message not delivered",
        "permanent error", "permanent failure", "user unknown", "mailbox unavailable", "address rejected", "recipient address rejected",
    ];

    private static readonly string[] SenalesConfirmacion =
    [
        "delivered:", "entregado:", "read:", "leido:", "leído:", "relayed:", "retransmitido:", "(success)", "(delay)", "delayed", "retrasada",
        "not read:", "no leido:", "no leído:",
    ];

    /// <summary>
    /// Es un REBOTE (no entrega). Una confirmación de entrega, de lectura o un aviso de retraso NO lo es (aunque sea un acuse):
    /// esos nunca cambian el estado del DP.
    /// </summary>
    public static bool EsRebote(string? asunto, string? cuerpo)
    {
        var a = (asunto ?? string.Empty).Trim().ToLowerInvariant();
        if (SenalesConfirmacion.Any(s => a.StartsWith(s, StringComparison.Ordinal) || a.Contains(s, StringComparison.Ordinal)))
            return false;
        var texto = $"{a}\n{Inicio(cuerpo, 4000).ToLowerInvariant()}";
        return SenalesRebote.Any(s => texto.Contains(s, StringComparison.Ordinal));
    }

    /// <summary>Todas las direcciones de correo del texto, en minúsculas.</summary>
    public static HashSet<string> Correos(string? texto) =>
        CorreoRegex().Matches(texto ?? string.Empty).Select(m => m.Value.Trim('.').ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// A quién no se entregó, según la parte del informe (no el mensaje original citado, que trae TODOS los destinatarios):
    /// «Final-Recipient: rfc822; x@y», «&lt;x@y&gt;:» al comienzo de línea (qmail/postfix) o, si no hay, las direcciones del
    /// texto antes de donde empieza el mensaje original.
    /// </summary>
    public static HashSet<string> DestinatariosFallidos(string? cuerpo)
    {
        var texto = cuerpo ?? string.Empty;
        var dsn = FinalRecipient().Matches(texto).Select(m => m.Groups[1].Value.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        dsn.UnionWith(LineaQmail().Matches(texto).Select(m => m.Groups[1].Value.ToLowerInvariant()));
        if (dsn.Count > 0)
            return dsn;
        var corte = InicioOriginal().Match(texto);
        return Correos(corte.Success ? texto[..corte.Index] : texto);
    }

    /// <summary>Motivo corto del rebote (código y texto del servidor), sin direcciones, hasta 150 caracteres.</summary>
    public static string MotivoCorto(string? cuerpo)
    {
        var texto = cuerpo ?? string.Empty;
        var linea = DiagnosticCode().Match(texto) is { Success: true } d ? d.Groups[1].Value
            : CodigoSmtp().Match(texto) is { Success: true } c ? c.Value
            : texto.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 10) ?? "rebote sin detalle";
        var limpio = Espacios().Replace(CorreoRegex().Replace(linea, "{correo}").Replace("<{correo}>", "{correo}", StringComparison.Ordinal), " ").Trim();
        return limpio.Length > 150 ? limpio[..150] + "…" : limpio;
    }

    private static string Inicio(string? texto, int maximo) => texto is null ? string.Empty : texto.Length > maximo ? texto[..maximo] : texto;

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant, 200)]
    private static partial Regex CorreoRegex();

    [GeneratedRegex(@"(?im)^\s*(?:Final|Original)-Recipient:\s*rfc822;\s*<?([A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,})>?", RegexOptions.CultureInvariant, 200)]
    private static partial Regex FinalRecipient();

    [GeneratedRegex(@"(?m)^\s*<([A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,})>:", RegexOptions.CultureInvariant, 200)]
    private static partial Regex LineaQmail();

    [GeneratedRegex(@"(?im)^\s*(?:-+\s*(?:original message|mensaje original|forwarded message|this is a copy of the message|below this line is a copy)|from:|de:|received:|return-path:|message-id:)", RegexOptions.CultureInvariant, 200)]
    private static partial Regex InicioOriginal();

    [GeneratedRegex(@"(?im)^\s*Diagnostic-Code:\s*(?:smtp;\s*)?(.+)$", RegexOptions.CultureInvariant, 200)]
    private static partial Regex DiagnosticCode();

    [GeneratedRegex(@"\b[45]\d\d[ \-][45]\.\d{1,3}\.\d{1,3}\b[^\n]{0,140}", RegexOptions.CultureInvariant, 200)]
    private static partial Regex CodigoSmtp();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, 200)]
    private static partial Regex Espacios();
}
