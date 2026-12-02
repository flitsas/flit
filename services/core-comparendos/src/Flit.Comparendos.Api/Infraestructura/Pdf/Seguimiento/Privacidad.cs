using System.Text.RegularExpressions;

namespace Flit.Comparendos.Api.Infraestructura.Pdf.Seguimiento;

/// <summary>
/// Datos personales en el PDF de seguimiento: el documento del conductor se enmascara («****5678») como en los correos
/// (<c>HtmlCorreo.Enmascarar</c>) y los correos de terceros salen como <c>ab***@dominio</c>. El correo del usuario interno
/// (el actor de un evento) se imprime tal cual, como la pantalla. Teléfono y dirección del conductor nunca se imprimen.
/// </summary>
public static partial class Privacidad
{
    /// <summary>«ab***@dominio.com»; un correo ilegible se reemplaza entero.</summary>
    public static string Correo(string? correo)
    {
        if (string.IsNullOrWhiteSpace(correo))
            return "—";
        var c = correo.Trim();
        var arroba = c.IndexOf('@', StringComparison.Ordinal);
        if (arroba <= 0 || arroba == c.Length - 1)
            return "***";
        var local = c[..arroba];
        return $"{local[..Math.Min(2, local.Length)]}***{c[arroba..]}";
    }

    /// <summary>«****5678» (igual que <c>HtmlCorreo.Enmascarar</c>).</summary>
    public static string Documento(string? documento) =>
        string.IsNullOrEmpty(documento) ? "—" : documento.Length <= 4 ? "****" : $"****{documento[^4..]}";

    /// <summary>Enmascara los correos y los números de documento que aparezcan dentro de un texto libre.</summary>
    public static string EnTexto(string? texto)
    {
        if (string.IsNullOrEmpty(texto))
            return texto ?? "";
        var t = CorreoEnTexto().Replace(texto, m => Correo(m.Value));
        return DocumentoEnTexto().Replace(t, m => $"{m.Groups["tipo"].Value}{m.Groups["sep"].Value}{Documento(SoloDigitos(m.Groups["numero"].Value))}");
    }

    private static string SoloDigitos(string s) => new(s.Where(char.IsDigit).ToArray());

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)+")]
    private static partial Regex CorreoEnTexto();

    // «CC 1234567», «NIT: 900.123.456-7», «documento 1234567», «cédula No. 1234567»: el número va enmascarado.
    [GeneratedRegex(@"(?<tipo>\b(?:CC|CE|NIT|TI|PA|PEP|PPT|documento|c[eé]dula|pasaporte)\b)(?<sep>\s*(?:No\.?|n[uú]mero)?\s*[:#]?\s*)(?<numero>\d[\d.\-]{4,})", RegexOptions.IgnoreCase)]
    private static partial Regex DocumentoEnTexto();
}
