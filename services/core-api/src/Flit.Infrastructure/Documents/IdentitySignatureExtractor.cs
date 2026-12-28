using Flit.Tramites.Application.Identity;
using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.Advanced;
using PdfSharpCore.Pdf.IO;

namespace Flit.Infrastructure.Documents;

/// <summary>
/// Recorte de la rúbrica del certificado Kyverum a partir de XObject /Image (ADR-0054).
/// Si el PDF está aplanado y no hay imagen decodificable a PNG, devuelve null.
/// </summary>
internal sealed class IdentitySignatureExtractor : IIdentitySignatureExtractor
{
    public IdentitySignatureCrop? TryExtract(byte[] pdfBytes)
    {
        if (pdfBytes is not { Length: > 4 })
            return null;

        try
        {
            using var input = new MemoryStream(pdfBytes, writable: false);
            using var doc = PdfReader.Open(input, PdfDocumentOpenMode.Import);
            Candidate? bestSignature = null;
            Candidate? bestAny = null;

            foreach (PdfPage page in doc.Pages)
            {
                foreach (var dict in EnumerateImageDicts(page))
                {
                    var png = PdfXObjectPngDecoder.TryDecode(dict);
                    if (png is not { Length: > 0 } || png.Length > IdentitySignatureImageFormat.MaxArtifactBytes)
                        continue;
                    if (!TryMeasure(png, out var width, out var height))
                        continue;

                    // Bug #13304 (review de seguridad) — solo se decodifica completa para contar colores
                    // la imagen que ya tiene forma de rúbrica (dimensiones de cabecera vía Identify); fotos,
                    // QR y logos fuera de rango quedan con el peor puntaje de paleta sin tocar sus píxeles.
                    var colors = Candidate.IsSignatureShaped(width, height)
                        ? PdfXObjectPngDecoder.CountVisibleColors(png, Candidate.LowPaletteMax)
                        : int.MaxValue;
                    // Opción A: el relleno se mide sobre la tinta de documento, no sobre el RGB
                    // opaco del XObject (RasterToPng aún no aplica /SMask). El logo FLIT relleno
                    // (~30 %) pierde frente a la rúbrica de trazo fino (~3 %).
                    var fill = Candidate.IsSignatureShaped(width, height)
                        ? PdfXObjectPngDecoder.VisibleFillRatio(PdfXObjectPngDecoder.ToDocumentInk(png))
                        : 1;
                    var candidate = new Candidate(
                        png,
                        width,
                        height,
                        PdfXObjectPngDecoder.HasTransparencyMask(dict),
                        colors,
                        fill);
                    if (bestAny is null || candidate.Beats(bestAny))
                        bestAny = candidate;
                    if (candidate.LooksLikeSignature && (bestSignature is null || candidate.Beats(bestSignature)))
                        bestSignature = candidate;
                }
            }

            var best = bestSignature ?? bestAny;
            if (best is null)
                return null;

            var ink = PdfXObjectPngDecoder.ToDocumentInk(best.Png);
            return PdfXObjectPngDecoder.LooksLikeSignatureArtifact(ink) ? new IdentitySignatureCrop(ink) : null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or InsufficientExecutionStackException))
        {
            return null;
        }
    }

    /// <summary>
    /// HU #14951 — fotos del certificado (rostro, anverso, reverso). SUPUESTO a validar con un certificado real: el PDF trae
    /// las tres fotos como XObject /Image sin máscara (/SMask ni /Mask), JPEG (DCT), de lado mayor ≥ 300 px y de igual
    /// tamaño (p. ej. 1280x960), en este orden de aparición (página, luego orden del diccionario de recursos): rostro, anverso,
    /// reverso. La rúbrica lleva /SMask, el logo mide ~200 px de alto y el QR ~132 px, así que no entran. Con 1 o 2 fotos se
    /// asignan en ese mismo orden; con más de 3 la heurística no es fiable y no se clasifica ninguna. Se entrega el archivo
    /// original sin reencodar.
    /// </summary>
    public IdentityCertificateCaptures? TryExtractCaptures(byte[] pdfBytes)
    {
        if (pdfBytes is not { Length: > 4 })
            return null;

        try
        {
            using var input = new MemoryStream(pdfBytes, writable: false);
            using var doc = PdfReader.Open(input, PdfDocumentOpenMode.Import);
            var photos = new List<byte[]>();
            foreach (PdfPage page in doc.Pages)
            {
                foreach (var dict in EnumerateImageDicts(page))
                {
                    if (PdfXObjectPngDecoder.HasTransparencyMask(dict))
                        continue;
                    var bytes = TryReadPhoto(dict);
                    if (bytes is not null)
                        photos.Add(bytes);
                }
            }

            if (photos.Count is 0 or > 3)
                return null;

            return new IdentityCertificateCaptures(
                photos[0],
                photos.Count > 1 ? photos[1] : null,
                photos.Count > 2 ? photos[2] : null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or InsufficientExecutionStackException))
        {
            return null;
        }
    }

    /// <summary>Tope de bytes de una foto del certificado (las de 1280x960 pesan unos cientos de KB).</summary>
    internal const int MaxCaptureBytes = 3_000_000;

    /// <summary>Foto candidata (JPEG tal cual; otro raster, como PNG) con lado menor ≥ 300 px, o <c>null</c>.</summary>
    private static byte[]? TryReadPhoto(PdfDictionary dict)
    {
        var raw = dict.Stream?.Value;
        if (raw is not { Length: > 0 } || raw.Length > MaxCaptureBytes)
            return null;

        var isJpeg = IdentitySignatureImageFormat.IsJpeg(raw);
        var bytes = isJpeg ? raw : PdfXObjectPngDecoder.TryDecode(dict);
        if (bytes is not { Length: > 0 } || bytes.Length > MaxCaptureBytes)
            return null;
        if (!TryMeasure(bytes, out var width, out var height) || Math.Min(width, height) < 300)
            return null;

        // Un raster no JPEG con forma de rúbrica (apaisado y ≤ 1 M px) es la firma sin máscara, no una foto.
        return isJpeg || !Candidate.IsSignatureShaped(width, height) ? bytes : null;
    }

    /// <summary>
    /// Bug #13304 — además de tinta visible exige fondo transparente y paleta baja: el logo «Verify»
    /// persistido por error deja de valer y la captura lo re-extrae (autocorrección).
    /// El logo FLIT 900x291 con /SMask también queda fuera por relleno alto.
    /// </summary>
    internal static bool IsSignatureShapedForTests(int width, int height) => Candidate.IsSignatureShaped(width, height);

    public bool IsUsableInk(byte[] imageBytes) =>
        PdfXObjectPngDecoder.LooksLikeSignatureArtifact(imageBytes);

    // Bug #14661 — firma manual opaca de fondo blanco: sin filtro de transparencia/paleta de Kyverum.
    public byte[]? PrepareManualSignature(byte[] imageBytes) =>
        PdfXObjectPngDecoder.PrepareManualSignature(imageBytes);

    private static IEnumerable<PdfDictionary> EnumerateImageDicts(PdfPage page)
    {
        var resources = ResolveDict(page.Elements["/Resources"]);
        foreach (var dict in EnumerateFromResources(resources, depth: 0))
            yield return dict;
    }

    private static IEnumerable<PdfDictionary> EnumerateFromResources(PdfDictionary? resources, int depth)
    {
        if (resources is null || depth > 8)
            yield break;

        var xObjects = ResolveDict(resources.Elements["/XObject"]);
        if (xObjects is null)
            yield break;

        foreach (var item in xObjects.Elements.Values)
        {
            var dict = ResolveDict(item);
            if (dict is null)
                continue;

            if (IsImageXObject(dict))
            {
                yield return dict;
                continue;
            }

            if (IsFormXObject(dict))
            {
                var inner = ResolveDict(dict.Elements["/Resources"]);
                foreach (var nested in EnumerateFromResources(inner, depth + 1))
                    yield return nested;
            }
        }
    }

    private static PdfDictionary? ResolveDict(PdfItem? item) =>
        item as PdfDictionary ?? (item as PdfReference)?.Value as PdfDictionary;

    private static bool IsImageXObject(PdfDictionary dict) =>
        SubtypeContains(dict, "Image");

    private static bool IsFormXObject(PdfDictionary dict) =>
        SubtypeContains(dict, "Form");

    private static bool SubtypeContains(PdfDictionary dict, string token)
    {
        var subtype = dict.Elements.GetString("/Subtype")
                      ?? dict.Elements.GetName("/Subtype");
        return !string.IsNullOrWhiteSpace(subtype)
               && subtype.Contains(token, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool TryMeasure(byte[] png, out int width, out int height)
    {
        width = 0;
        height = 0;
        try
        {
            // HU #13371 — solo PNG/JPEG llegan a ImageSharp (códecs TIFF de 2.1.11 con avisos abiertos).
            var info = PngJpegImageDecoding.Identify(png);
            if (info is null || info.Width < 8 || info.Height < 8)
                return false;
            width = info.Width;
            height = info.Height;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Bug #13304 — señal principal: transparencia (/SMask o /Mask) y luego paleta baja.
    /// El relleno de tinta desempata antes que el aspecto: un logo de marca con /SMask es más
    /// apaisado que la rúbrica y, si empataba en puntaje, ganaba por aspecto.
    /// </summary>
    private sealed record Candidate(byte[] Png, int Width, int Height, bool HasMask, int Colors, double Fill)
    {
        /// <summary>
        /// Umbral para ORDENAR candidatos: la rúbrica cruda de Kyverum trae ~20 colores y un logo o una
        /// foto miles. Es más estricto que <see cref="PdfXObjectPngDecoder.SignaturePaletteMax"/> (1024),
        /// que decide si se ACEPTA el recorte ya convertido a tinta, donde el antialias de un trazo sobre
        /// fondo claro puede sumar cientos de tonos y no debe tumbar una rúbrica legítima.
        /// </summary>
        public const int LowPaletteMax = 256;

        private int Score => (HasMask ? 2 : 0) + (Colors <= LowPaletteMax ? 1 : 0);

        public int Area => Width * Height;

        public double Aspect => Height == 0 ? 0 : (double)Width / Height;

        /// <summary>Descarta fotos de cédula (verticales o muy grandes) y QR/logo (casi cuadrados y chicos).</summary>
        public bool LooksLikeSignature => IsSignatureShaped(Width, Height);

        /// <summary>
        /// Área máxima de una rúbrica. Kyverum pasó de entregarla en 672x270 (~181 mil píxeles) a 1192x540 (~644 mil):
        /// con el tope anterior de 400 mil la rúbrica quedaba fuera, ganaba el logo de la cabecera y la captura se
        /// omitía para todas las partes y el mandatario. El nuevo tope deja fuera las fotos de la cédula en cualquier
        /// orientación (1280x960 = ~1,23 millones), que así no se decodifican completas (Bug #13304).
        /// </summary>
        public const long MaxSignatureArea = PdfXObjectPngDecoder.MaxSignatureArea;

        public static bool IsSignatureShaped(int width, int height) =>
            PdfXObjectPngDecoder.IsSignatureShaped(width, height);

        public bool Beats(Candidate other)
        {
            if (Score != other.Score)
                return Score > other.Score;
            if (Math.Abs(Fill - other.Fill) > 0.05)
                return Fill < other.Fill;
            return Aspect > other.Aspect || (Math.Abs(Aspect - other.Aspect) <= 0.15 && Area < other.Area);
        }
    }
}
