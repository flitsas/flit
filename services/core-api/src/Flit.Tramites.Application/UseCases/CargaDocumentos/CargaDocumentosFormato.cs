namespace Flit.Tramites.Application.UseCases.CargaDocumentos;

/// <summary>
/// Épica #14676 (HU #14997) — formato REAL de un archivo por sus primeros bytes («magic bytes»), no por la extensión ni por el
/// <c>Content-Type</c> que declara el cliente. Admite los formatos de los adjuntos (PDF, JPG, PNG, WEBP) y reconoce el zip.
/// </summary>
public static class CargaDocumentosFormato
{
    public const string Pdf = "application/pdf";
    public const string Jpeg = "image/jpeg";
    public const string Png = "image/png";
    public const string Webp = "image/webp";
    public const string Zip = "application/zip";

    /// <summary>Bytes que hay que leer para decidir el formato.</summary>
    public const int BytesCabecera = 16;

    /// <summary>El tipo detectado, o <c>null</c> si no es ninguno de los admitidos (un .exe, un texto…).</summary>
    public static string? Detectar(ReadOnlySpan<byte> cabecera)
    {
        if (cabecera.StartsWith("%PDF-"u8))
            return Pdf;
        if (cabecera.Length >= 3 && cabecera[0] == 0xFF && cabecera[1] == 0xD8 && cabecera[2] == 0xFF)
            return Jpeg;
        if (cabecera.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
            return Png;
        if (cabecera.Length >= 12 && cabecera[..4].SequenceEqual("RIFF"u8) && cabecera.Slice(8, 4).SequenceEqual("WEBP"u8))
            return Webp;
        if (cabecera.StartsWith(new byte[] { 0x50, 0x4B, 0x03, 0x04 }) || cabecera.StartsWith(new byte[] { 0x50, 0x4B, 0x05, 0x06 }))
            return Zip;
        return null;
    }

    public static bool EsZip(string? mimetype) => string.Equals(mimetype, Zip, StringComparison.Ordinal);
}
