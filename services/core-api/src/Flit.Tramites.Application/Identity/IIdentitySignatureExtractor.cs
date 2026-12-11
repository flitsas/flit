namespace Flit.Tramites.Application.Identity;

/// <summary>PNG recortado de la rúbrica del certificado de identidad Kyverum.</summary>
public sealed record IdentitySignatureCrop(byte[] PngBytes);

/// <summary>
/// Fotos del certificado Kyverum ya clasificadas (HU #14951, Feature #14943): rostro, anverso y reverso de la cédula.
/// Cada una es el archivo JPEG/PNG tal como viene en el PDF (sin reencodar); <c>null</c> si el certificado no la trae.
/// </summary>
public sealed record IdentityCertificateCaptures(byte[]? Face, byte[]? Front, byte[]? Back)
{
    public bool HasAny => Face is not null || Front is not null || Back is not null;
}

/// <summary>
/// Extrae la imagen de firma manuscrita del PDF del certificado. Devuelve <c>null</c> si el PDF no
/// trae un XObject de imagen anclable (layout aplanado, mock, PDF vacío). No lanza por layout.
/// </summary>
public interface IIdentitySignatureExtractor
{
    IdentitySignatureCrop? TryExtract(byte[] pdfBytes);

    /// <summary>
    /// HU #14951 — rostro, anverso y reverso del certificado. Misma filosofía que <see cref="TryExtract"/>: no lanza por
    /// layout; <c>null</c> si no hay ninguna foto clasificable. Clasificación por heurística (ver la implementación).
    /// </summary>
    IdentityCertificateCaptures? TryExtractCaptures(byte[] pdfBytes);

    /// <summary>
    /// True si el PNG/JPEG guardado tiene tinta visible (no es el recorte negro opaco de Kyverum
    /// ni un recorte vacío tras quitar el fondo), fondo transparente y paleta baja. Bug #13304: el logo
    /// «Verify» opaco y de color continuo no cuenta como rúbrica y la captura lo re-extrae.
    /// </summary>
    bool IsUsableInk(byte[] imageBytes);

    /// <summary>
    /// Bug #14661 — firma de una validación MANUAL lista para estamparse en un documento: exige solo tinta visible
    /// (no aplica el filtro de transparencia/paleta de Kyverum de <see cref="IsUsableInk"/>) y devuelve un PNG con el
    /// fondo blanco/casi blanco transparente. Devuelve <c>null</c> si no hay tinta o el formato no es PNG/JPEG.
    /// </summary>
    byte[]? PrepareManualSignature(byte[] imageBytes);
}
