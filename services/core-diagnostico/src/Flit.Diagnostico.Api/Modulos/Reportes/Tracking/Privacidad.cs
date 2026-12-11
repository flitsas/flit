using System.Text.RegularExpressions;

namespace Flit.Diagnostico.Api.Modulos.Reportes.Tracking;

/// <summary>
/// Datos personales en el PDF de seguimiento: el documento del conductor se enmascara («****5678») como en los correos
/// (<c>HtmlCorreo.Enmascarar</c>) y los correos de terceros salen como <c>ab***@dominio</c>. El correo del usuario interno
/// (el actor de un evento) se imprime tal cual, como la pantalla. Teléfono y dirección del conductor nunca se imprimen.
/// <para>Portado de core-comparendos (<c>Infraestructura/Pdf/Seguimiento/Privacidad.cs</c>, Feature B) a core-diagnostico (vía core-ict, Feature B Oleada 5) sin referenciar esos servicios: si se corrige aquí, revisar también allá.</para>
/// </summary>
internal static partial class Privacidad
{
    /// <summary>«ab***@dominio.com»; un correo ilegible se reemplaza entero (lo usa <see cref="EnTexto"/>).</summary>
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
        try
        {
            // Precorte: sin «@» no hay correo que buscar (la expresión es cuadrática sobre una corrida larga sin «@»).
            var t = texto.Contains('@', StringComparison.Ordinal) ? CorreoEnTexto().Replace(texto, m => Correo(m.Value)) : texto;
            return MascararNumeros(t);
        }
        catch (RegexMatchTimeoutException)
        {
            // Falla CERRADO: un texto que no se pudo revisar a tiempo no se imprime (podría llevar un dato personal sin enmascarar).
            return "No se muestra";
        }
    }

    private static string MascararNumeros(string t)
    {
        t = DocumentoEnTexto().Replace(t, m => $"{m.Groups["tipo"].Value}{m.Groups["sep"].Value}{Documento(SoloDigitos(m.Groups["numero"].Value))}");
        return TelefonoEnTexto().Replace(t, m => $"{m.Groups["tipo"].Value}{m.Groups["sep"].Value}{Documento(SoloDigitos(m.Groups["numero"].Value))}");
    }

    private static string SoloDigitos(string s) => new(s.Where(char.IsDigit).ToArray());

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)+", RegexOptions.None, matchTimeoutMilliseconds: 250)]
    private static partial Regex CorreoEnTexto();

    // «CC 1234567», «NIT: 900.123.456-7», «documento 1234567», «cédula No. 1234567»: el número va enmascarado.
    // Una FECHA tras la palabra clave («documento 2024-05-01», «CC 01/05/2024») no es un documento: no se enmascara. Solo con palabra
    // clave: un número suelto puede ser un comparendo, un valor o un radicado y se perdería.
    [GeneratedRegex(@"(?<tipo>\b(?:CC|CE|NIT|TI|PA|PEP|PPT|documento|c[eé]dula|pasaporte)\b)(?<sep>\s*(?:No\.?|n[uú]mero)?\s*[:#]?\s*)(?!\d{4}-\d{2}-\d{2}|\d{1,2}[/-]\d{1,2}[/-]\d{2,4})(?<numero>\d[\d.\-]{4,})", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 250)]
    private static partial Regex DocumentoEnTexto();

    // «teléfono 3001234567», «celular: 300 123 4567», «móvil +57 300…»: el número va enmascarado como el documento.
    [GeneratedRegex(@"(?<tipo>\b(?:tel[eé]fono|tel|celular|m[oó]vil)\b)(?<sep>\s*[:#]?\s*)(?<numero>\+?\d[\d\s().\-]{5,}\d)", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 250)]
    private static partial Regex TelefonoEnTexto();
}
