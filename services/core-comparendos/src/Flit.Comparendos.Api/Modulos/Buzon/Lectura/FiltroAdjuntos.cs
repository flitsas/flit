using System.Security.Cryptography;
using System.Text;

namespace Flit.Comparendos.Api.Modulos.Buzon.Lectura;

/// <summary>
/// Épica #14915 (JULES, bloquea el PR): del buzón solo entra PDF verificado por contenido, de hasta 20 MB, sin cifrar y sin
/// archivos incrustados ni código. Se descartan comprimidos, correos anidados y cualquier otro tipo. Primero se filtra por
/// lo que dice el buzón (sin descargar) y luego por los bytes descargados.
/// </summary>
public static class FiltroAdjuntos
{
    public const long MaximoBytes = 20L * 1024 * 1024;

    private static readonly byte[] Cabecera = "%PDF-"u8.ToArray();
    private static readonly byte[] Cifrado = "/Encrypt"u8.ToArray();

    /// <summary>Archivos incrustados, JavaScript o acciones de lanzar: un PDF así puede esconder otro archivo o código.</summary>
    private static readonly byte[][] Activo = ["/EmbeddedFile"u8.ToArray(), "/JavaScript"u8.ToArray(), "/JS"u8.ToArray(), "/Launch"u8.ToArray()];

    private static readonly string[] ExtensionesProhibidas =
        [".zip", ".rar", ".7z", ".gz", ".tgz", ".tar", ".bz2", ".xz", ".eml", ".msg", ".exe", ".js", ".html", ".htm"];

    /// <summary>Antes de descargar: nombre, tipo declarado y tamaño. Null si sirve; si no, el motivo.</summary>
    public static string? MotivoPrevio(AdjuntoBuzon adjunto)
    {
        ArgumentNullException.ThrowIfNull(adjunto);
        var extension = Path.GetExtension(adjunto.Nombre ?? string.Empty).ToLowerInvariant();
        if (ExtensionesProhibidas.Contains(extension))
            return "tipo-prohibido";
        if (extension != ".pdf")
            return "no-pdf";
        var tipo = (adjunto.ContentType ?? string.Empty).ToLowerInvariant();
        if (tipo.Length > 0 && tipo != "application/pdf" && tipo != "application/octet-stream" && tipo != "application/x-pdf")
            return "no-pdf";
        if (adjunto.TamanoBytes > MaximoBytes)
            return "muy-grande";
        return null;
    }

    /// <summary>Con los bytes: firma %PDF-, tamaño y sin cifrado. Null si sirve; si no, el motivo.</summary>
    public static string? MotivoContenido(ReadOnlySpan<byte> contenido)
    {
        if (contenido.Length == 0)
            return "vacio";
        if (contenido.Length > MaximoBytes)
            return "muy-grande";
        // Algunos generadores dejan basura antes de la cabecera; se tolera solo en los primeros 1024 bytes (como los lectores).
        var inicio = contenido[..Math.Min(contenido.Length, 1024)];
        if (inicio.IndexOf(Cabecera) < 0)
            return "firma-no-pdf";
        if (contenido.IndexOf(Cifrado) >= 0)
            return "cifrado";
        foreach (var marca in Activo)
        {
            if (contenido.IndexOf(marca) >= 0)
                return "contenido-activo";
        }

        return null;
    }

    public static string Sha256(ReadOnlySpan<byte> contenido) => Convert.ToHexStringLower(SHA256.HashData(contenido));

    /// <summary>Nombre seguro para guardar: sin rutas, sin caracteres de control ni de formato (p. ej. U+202E, que invierte
    /// el texto en pantalla) y de hasta 255.</summary>
    public static string NombreSeguro(string? nombre)
    {
        var limpio = new StringBuilder();
        foreach (var c in Path.GetFileName(nombre ?? string.Empty))
            limpio.Append(char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format || c is '/' or '\\' or ':' or '"' or '<' or '>' or '|' or '?' or '*' ? '_' : c);
        var resultado = limpio.ToString().Trim();
        if (resultado.Length == 0)
            resultado = "adjunto.pdf";
        return resultado.Length > 255 ? resultado[^255..] : resultado;
    }
}
