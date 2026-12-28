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

    /// <summary>Lo que se examina de un acuse (JULES: sin recorrer cuerpos enormes).</summary>
    public const int MaximoTexto = 20_000;

    /// <summary>Todas las direcciones de correo del texto (hasta <see cref="MaximoTexto"/>), en minúsculas.</summary>
    public static HashSet<string> Correos(string? texto) =>
        CorreoRegex().Matches(Inicio(texto, MaximoTexto)).Select(m => m.Value.Trim('.').ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);

    private static readonly string[] RemitentesServidor = ["mailer-daemon", "postmaster", "microsoftexchange", "no-reply-dsn", "mail-daemon", "mailerdaemon"];

    /// <summary>JULES: el remitente es una cuenta de servidor de correo (quien emite los rebotes de verdad).</summary>
    public static bool RemitenteDeServidor(string? remitente)
    {
        var r = (remitente ?? string.Empty).Trim().ToLowerInvariant();
        var local = r.Contains('@', StringComparison.Ordinal) ? r[..r.IndexOf('@', StringComparison.Ordinal)] : r;
        return RemitentesServidor.Any(s => local.StartsWith(s, StringComparison.Ordinal));
    }

    /// <summary>
    /// A quién no se entregó, según la parte del informe (no el mensaje original citado, que trae TODOS los destinatarios):
    /// «Final-Recipient: rfc822; x@y», «&lt;x@y&gt;:» al comienzo de línea (qmail/postfix) o, si no hay, todas las direcciones del
    /// informe. JULES: lo citado lo escribió quien envió; ahí no se busca nada.
    /// </summary>
    public static HashSet<string> DestinatariosFallidos(string? cuerpo) => Nombrados(Informe(cuerpo)) is { Count: > 0 } dichos ? dichos : Correos(Informe(cuerpo));

    /// <summary>Para lo que confirma una persona, que ya leyó el correo: si el informe no nombra a nadie, lo que diga el texto entero.</summary>
    public static HashSet<string> DestinatariosQueConfirmaAlguien(string? cuerpo) =>
        DestinatariosFallidos(cuerpo) is { Count: > 0 } delInforme ? delInforme : Nombrados(Inicio(cuerpo, MaximoTexto));

    /// <summary>
    /// JULES: las que nombra el informe y a las que este envío no se mandó. Con una sola, el rebote puede ser de otro correo que cita el
    /// nuestro. Si el informe no dice a quién no llegó, se miran todas sus direcciones menos las de servidor y la nuestra, que salen en
    /// cualquier informe. Otra de nuestro dominio sí cuenta: escribir a una que no existe es la forma más fácil de provocar un rebote.
    /// </summary>
    public static IReadOnlyList<string> Ajenas(string? cuerpo, IReadOnlySet<string> enviadoA, string? buzonPropio)
    {
        ArgumentNullException.ThrowIfNull(enviadoA);
        var dichos = Nombrados(Informe(cuerpo));
        return [.. (dichos.Count > 0 ? dichos : Correos(Informe(cuerpo)).Where(c => !RemitenteDeServidor(c) && !string.Equals(c, buzonPropio?.Trim(), StringComparison.OrdinalIgnoreCase)))
            .Where(c => !enviadoA.Contains(c))];
    }

    /// <summary>La parte que escribió el servidor: hasta donde empieza el mensaje original.</summary>
    private static string Informe(string? cuerpo)
    {
        var texto = Inicio(cuerpo, MaximoTexto);
        return InicioOriginal().Match(texto) is { Success: true } corte ? texto[..corte.Index] : texto;
    }

    private static HashSet<string> Nombrados(string texto) =>
        [.. FinalRecipient().Matches(texto).Concat(LineaQmail().Matches(texto)).Select(m => m.Groups[1].Value.ToLowerInvariant())];

    /// <summary>Motivo corto del rebote (código y texto del servidor), sin direcciones, hasta 150 caracteres.</summary>
    public static string MotivoCorto(string? cuerpo)
    {
        var texto = Inicio(cuerpo, MaximoTexto);
        var linea = DiagnosticCode().Match(texto) is { Success: true } d ? d.Groups[1].Value
            : CodigoSmtp().Match(texto) is { Success: true } c ? c.Value
            : texto.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 10) ?? "rebote sin detalle";
        // JULES: el texto lo controla quien envía: sin direcciones ni caracteres invisibles o de control (p. ej. U+202E).
        var sinControl = new string(linea.Where(ch => !char.IsControl(ch) && char.GetUnicodeCategory(ch) is not (System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.PrivateUse or System.Globalization.UnicodeCategory.Surrogate or System.Globalization.UnicodeCategory.OtherNotAssigned)).ToArray());
        var limpio = Espacios().Replace(CorreoRegex().Replace(sinControl, "{correo}").Replace("<{correo}>", "{correo}", StringComparison.Ordinal), " ").Trim();
        return limpio.Length > 150 ? limpio[..150] + "…" : limpio;
    }

    /// <summary>
    /// REX (ronda 8): lo que ve el cliente (línea de tiempo, lote): solo el código SMTP y un texto neutro, sin nombres de
    /// servidores ni proveedores. El detalle técnico (<see cref="MotivoCorto"/>) queda en los datos extraídos del correo.
    /// </summary>
    public static string MotivoCliente(string? cuerpo)
    {
        var texto = Inicio(cuerpo, MaximoTexto);
        var m = CodigoCompleto().Match(texto);
        var basico = m.Success ? m.Groups[1].Value : null;
        var extendido = m.Success ? m.Groups[2].Value : CodigoExtendido().Match(texto) is { Success: true } e ? e.Value : null;
        var neutro = extendido switch
        {
            null => "el buzón del organismo no existe o rechazó el correo",
            _ when extendido.StartsWith('4') => "el servidor del organismo no lo aceptó por ahora",
            _ when extendido.Contains(".1.", StringComparison.Ordinal) => "el buzón del organismo no existe",
            _ when extendido.EndsWith(".2.2", StringComparison.Ordinal) => "el buzón del organismo está lleno",
            _ when extendido.Contains(".7.", StringComparison.Ordinal) => "el servidor del organismo rechazó el correo",
            _ => "el buzón del organismo no existe o rechazó el correo",
        };
        var codigo = string.Join(' ', new[] { basico, extendido }.Where(x => x is not null));
        return codigo.Length > 0 ? $"{codigo}, {neutro}" : neutro;
    }

    [GeneratedRegex(@"\b([45]\d\d)[ \-]([45]\.\d{1,3}\.\d{1,3})\b", RegexOptions.CultureInvariant, 200)]
    private static partial Regex CodigoCompleto();

    [GeneratedRegex(@"\b[45]\.\d{1,3}\.\d{1,3}\b", RegexOptions.CultureInvariant, 200)]
    private static partial Regex CodigoExtendido();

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
