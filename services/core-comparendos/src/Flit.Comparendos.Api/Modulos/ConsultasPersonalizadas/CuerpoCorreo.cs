using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Flit.Comparendos.Api.Modulos.ConsultasPersonalizadas;

/// <summary>
/// El cuerpo y el asunto editables del reporte por correo (Frente 7). El cliente escribe texto o HTML: el texto se
/// convierte en párrafos y el HTML se reconstruye con una lista blanca de etiquetas, SIN atributos salvo el enlace
/// (<c>http</c>, <c>https</c> o <c>mailto</c>). Lo que no está en la lista se descarta y su contenido se codifica, así que
/// lo que sale es siempre HTML construido por nosotros: no hay forma de colar scripts, estilos, formularios ni imágenes.
///
/// <para>Se sanea SIEMPRE al armar el correo (vista previa y envío), no al guardar: lo guardado es lo que el cliente
/// escribió y es lo que vuelve a ver en el editor.</para>
/// </summary>
public static partial class CuerpoCorreo
{
    public const int MaxCuerpo = 20000;

    /// <summary>Donde va la tabla de comparendos.</summary>
    public const string MarcaTabla = "{{tabla}}";

    private static readonly HashSet<string> Permitidas = new(StringComparer.Ordinal)
        { "p", "br", "b", "strong", "i", "em", "u", "ul", "ol", "li", "h3", "h4", "a" };

    /// <summary>Su contenido tampoco se conserva (no es texto del cliente).</summary>
    private static readonly HashSet<string> ConContenidoDescartado = new(StringComparer.Ordinal)
        { "script", "style", "iframe", "object", "embed", "svg", "math", "template", "noscript", "head", "title", "textarea", "select", "option", "form", "button", "canvas", "audio", "video" };

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex Comentarios();

    [GeneratedRegex(@"<[^<>]*>", RegexOptions.Singleline)]
    private static partial Regex Etiquetas();

    [GeneratedRegex(@"^\s*<\s*(/?)\s*([a-zA-Z][a-zA-Z0-9]*)", RegexOptions.Singleline)]
    private static partial Regex NombreEtiqueta();

    [GeneratedRegex("""\bhref\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s>]+))""", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Href();

    [GeneratedRegex(@"<\s*/?\s*[a-zA-Z][^<>]*>")]
    private static partial Regex EtiquetaReal();

    /// <summary>Codifica lo que el HTML interpreta (&amp; &lt; &gt; comillas) y deja las tildes y la ñ como están.</summary>
    internal static string Codificar(string texto) =>
        texto.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal).Replace("'", "&#39;", StringComparison.Ordinal);

    [GeneratedRegex(@"[\u0000-\u0008\u000B\u000C\u000E-\u001F\u007F\u0085\u2028\u2029]")]
    private static partial Regex Control();

    [GeneratedRegex(@"<p>\s*\{\{\s*tabla\s*\}\}\s*</p>", RegexOptions.IgnoreCase)]
    private static partial Regex ParrafoDeTabla();

    [GeneratedRegex(@"\{\{\s*(tabla|empresa|total|fecha|analisis)\s*\}\}", RegexOptions.IgnoreCase)]
    private static partial Regex Variable();

    /// <summary>Una sola línea, sin saltos (un salto en el asunto es una puerta a inyectar encabezados) y sin espacios de más.</summary>
    public static string? LimpiarAsunto(string? asunto)
    {
        if (string.IsNullOrWhiteSpace(asunto))
            return null;
        var limpio = Control().Replace(asunto, " ").Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
        limpio = Regex.Replace(limpio, @"\s{2,}", " ").Trim();
        return limpio.Length == 0 ? null : limpio;
    }

    /// <summary>El cuerpo como HTML seguro, con las marcas <c>{{...}}</c> todavía sin reemplazar.</summary>
    public static string Sanear(string? cuerpo)
    {
        if (string.IsNullOrWhiteSpace(cuerpo))
            return string.Empty;
        var texto = Control().Replace(cuerpo.Replace("\r\n", "\n").Replace('\r', '\n'), string.Empty);
        // «Total < 5» es texto; solo una etiqueta de verdad («<p>», «</b>», «<a href…>») lo vuelve HTML.
        return EtiquetaReal().IsMatch(texto) ? DeHtml(texto) : DeTexto(texto);
    }

    private static string DeTexto(string texto)
    {
        var sb = new StringBuilder();
        foreach (var parrafo in Regex.Split(texto.Trim(), @"\n\s*\n"))
        {
            if (string.IsNullOrWhiteSpace(parrafo))
                continue;
            sb.Append("<p>").Append(Codificar(parrafo.Trim()).Replace("\n", "<br>", StringComparison.Ordinal)).Append("</p>");
        }

        return sb.ToString();
    }

    private static string DeHtml(string html)
    {
        html = Comentarios().Replace(html, string.Empty);
        var sb = new StringBuilder();
        var abiertas = new Stack<string>();
        string? descartando = null;
        var pos = 0;
        foreach (Match m in Etiquetas().Matches(html))
        {
            if (descartando is null)
                Texto(sb, html[pos..m.Index]);
            pos = m.Index + m.Length;

            var nombre = NombreEtiqueta().Match(m.Value);
            if (!nombre.Success)
                continue;
            var cierra = nombre.Groups[1].Value == "/";
            var tag = nombre.Groups[2].Value.ToLowerInvariant();

            if (descartando is not null)
            {
                if (cierra && tag == descartando)
                    descartando = null;
                continue;
            }

            if (ConContenidoDescartado.Contains(tag))
            {
                if (!cierra && !m.Value.EndsWith("/>", StringComparison.Ordinal))
                    descartando = tag;
                continue;
            }

            if (!Permitidas.Contains(tag))
                continue; // se descarta la etiqueta; su texto se conserva
            if (tag == "br")
            {
                sb.Append("<br>");
                continue;
            }

            if (cierra)
            {
                if (!abiertas.Contains(tag))
                    continue;
                while (abiertas.Pop() is var tope)
                {
                    sb.Append("</").Append(tope).Append('>');
                    if (tope == tag)
                        break;
                }

                continue;
            }

            if (tag == "a")
            {
                var destino = EnlaceSeguro(m.Value);
                if (destino is null)
                    continue; // sin enlace válido queda solo el texto
                sb.Append("<a href=\"").Append(Codificar(destino)).Append("\">");
            }
            else
            {
                sb.Append('<').Append(tag).Append('>');
            }

            abiertas.Push(tag);
        }

        if (descartando is null)
            Texto(sb, html[pos..]);
        while (abiertas.Count > 0)
            sb.Append("</").Append(abiertas.Pop()).Append('>');
        return sb.ToString();
    }

    private static void Texto(StringBuilder sb, string trozo)
    {
        if (trozo.Length > 0)
            sb.Append(Codificar(WebUtility.HtmlDecode(trozo)));
    }

    private static string? EnlaceSeguro(string etiqueta)
    {
        var m = Href().Match(etiqueta);
        if (!m.Success)
            return null;
        var valor = WebUtility.HtmlDecode(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value).Trim();
        if (valor.Any(char.IsControl) || valor.Any(char.IsWhiteSpace) || valor.Contains("{{", StringComparison.Ordinal))
            return null;
        return valor.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || valor.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || valor.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
            ? valor
            : null;
    }

    /// <summary>
    /// Pone la tabla donde dice <c>{{tabla}}</c> (sin tabla en el texto, va al final) y reemplaza las variables
    /// (<c>{{empresa}}</c>, <c>{{total}}</c>, <c>{{fecha}}</c>, <c>{{analisis}}</c>) con valores ya codificados.
    /// </summary>
    public static string Armar(string? cuerpo, string tablaHtml, string empresa, string total, string fecha, string analisis)
    {
        var html = Sanear(cuerpo);
        var conTabla = Variable().Matches(html).Any(m => m.Groups[1].Value.Equals("tabla", StringComparison.OrdinalIgnoreCase));
        if (!conTabla)
            html += MarcaTabla;
        html = ParrafoDeTabla().Replace(html, "{{tabla}}");
        var valores = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["empresa"] = Codificar(empresa),
            ["total"] = Codificar(total),
            ["fecha"] = Codificar(fecha),
            // El análisis se arma con las filas de ESTE envío; texto plano, codificado como el resto.
            ["analisis"] = Codificar(analisis),
        };
        // Una sola pasada: lo que se inserta no se vuelve a interpretar (el nombre de una empresa con «{{tabla}}» no hace nada).
        // La tabla va UNA vez (la primera marca): repetir la marca no multiplica un correo que ya es el más grande.
        var tablaPuesta = false;
        return Variable().Replace(html, m =>
        {
            if (!m.Groups[1].Value.Equals("tabla", StringComparison.OrdinalIgnoreCase))
                return valores[m.Groups[1].Value];
            if (tablaPuesta)
                return string.Empty;
            tablaPuesta = true;
            return tablaHtml;
        });
    }

    /// <summary>El asunto con sus variables, en texto plano y de una sola línea.</summary>
    public static string ArmarAsunto(string? asunto, string porDefecto, string empresa, string total, string fecha)
    {
        // El de por defecto lleva el nombre de la consulta, que escribe el cliente: también se limpia.
        var predeterminado = LimpiarAsunto(porDefecto) ?? "Reporte de comparendos";
        if (LimpiarAsunto(asunto) is not { } a)
            return predeterminado;
        var valores = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["empresa"] = empresa, ["total"] = total, ["fecha"] = fecha, ["tabla"] = string.Empty, ["analisis"] = string.Empty };
        var armado = Variable().Replace(a, m => valores[m.Groups[1].Value]);
        return LimpiarAsunto(armado) ?? predeterminado;
    }
}
