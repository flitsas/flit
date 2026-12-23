using System.Buffers.Binary;
using Flit.Comparendos.Api.Infraestructura.Pdf;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Plataforma;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace Flit.Comparendos.Api.Modulos.Marca;

/// <summary>
/// Una imagen que sí se puede usar en un membrete. El tipo y las medidas salen de sus bytes, no de lo que dijo el navegador, y
/// <see cref="Contenido"/> es una copia limpia: sin ubicación ni otros metadatos de la cámara, sin comentarios y sin nada pegado al
/// final, porque las imágenes del correo son públicas.
/// </summary>
/// <param name="Girada">El JPG pide girarse al mostrarlo. Sin sus metadatos saldría acostado.</param>
internal sealed record ImagenMembrete(byte[] Contenido, string ContentType, int Ancho, int Alto, bool Girada = false)
{
    public const int MaximoBytes = 400 * 1024;
    public const int MaximoLado = 5000;
    public const int MaximoPixeles = 6_000_000;

    /// <summary>Ancho sobre alto de una hoja carta. Una hoja completa de otra proporción se vería estirada.</summary>
    private const double ProporcionCarta = 8.5 / 11;

    /// <summary>
    /// La regla de S3.2 para documentos y correos: una imagen que llena el ancho del espacio sin pasarse de su alto va de borde a borde.
    /// Una más corta es un logo, y va dentro de los márgenes.
    /// </summary>
    internal bool CubreElAncho(double ancho, double alto) => Alto > 0 && (double)Ancho / Alto >= Tolerancia * ancho / alto;

    /// <summary>Una banda hecha a la medida puede quedar uno o dos píxeles más alta.</summary>
    private const double Tolerancia = 0.988;

    /// <summary>
    /// Con cuántos píxeles de ancho se ve en un correo. Vacío = de borde a borde, solo si los tiene de verdad. Un logo nunca se agranda ni
    /// pasa de <see cref="AltoLogoCorreo"/>: uno cuadrado o vertical ocuparía media pantalla.
    /// </summary>
    internal int? AnchoEnCorreo => Ancho >= HtmlCorreo.Ancho && CubreElAncho(HtmlCorreo.Ancho, AltoBandaCorreo) ? null
        : Math.Max(1, (int)Math.Min(Math.Min(Ancho, HtmlCorreo.Ancho - (2 * HtmlCorreo.Margen)), (double)AltoLogoCorreo * Ancho / Math.Max(Alto, 1)));

    /// <summary>El alto de la cabecera más alta de hoy (la de Renting: 1280 por 400, que se ve de 640 por 200).</summary>
    internal const int AltoBandaCorreo = 200;
    internal const int AltoLogoCorreo = 120;

    private static ReadOnlySpan<byte> FirmaPng => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Comprueba peso, tipo, medidas y que de verdad se pueda dibujar en un PDF. Lanza <see cref="ReglaException"/> si no sirve.</summary>
    public static ImagenMembrete Validar(byte[] contenido, bool hojaCompleta)
    {
        ArgumentNullException.ThrowIfNull(contenido);
        if (contenido.Length is 0 or > MaximoBytes)
            throw new ReglaException("IMAGEN_PESO_INVALIDO", "La imagen debe pesar máximo 400 KB. Redúcela y vuelve a cargarla.");
        if (!EsImagen(contenido))
            throw new ReglaException("IMAGEN_TIPO_INVALIDO", "La imagen debe ser PNG o JPG.");
        // Las medidas se revisan antes de abrirla: una de pocos KB puede declarar miles de millones de píxeles.
        if (Leer(contenido) is not { Ancho: > 0, Alto: > 0 } imagen)
            throw Danada();
        if (imagen.Ancho > MaximoLado || imagen.Alto > MaximoLado || (long)imagen.Ancho * imagen.Alto > MaximoPixeles)
            throw new ReglaException("IMAGEN_MEDIDAS_INVALIDAS", $"La imagen mide {imagen.Ancho} por {imagen.Alto} píxeles. Redúcela a máximo 5.000 por lado, y que ancho por alto no pase de 6 millones.");
        if (imagen.Girada)
            throw new ReglaException("IMAGEN_GIRADA", "La foto está guardada de lado. Ábrela, gírala, guárdala y vuelve a cargarla.");
        if (hojaCompleta && Math.Abs(((double)imagen.Ancho / imagen.Alto / ProporcionCarta) - 1) > 0.03)
            throw new ReglaException("IMAGEN_PROPORCION_INVALIDA", "La imagen de página completa debe tener la proporción de una hoja carta vertical (21,6 por 27,9 cm).");
        if (!SePuedeDibujar(imagen.Contenido))
            throw Danada();
        return imagen;
    }

    /// <summary>El tipo de una imagen que ya pasó por <see cref="Validar"/>.</summary>
    internal static string TipoDe(ReadOnlySpan<byte> guardada) => EsPng(guardada) ? "image/png" : "image/jpeg";

    /// <summary>Si empieza como un PNG o un JPG. No comprueba que esté completa.</summary>
    internal static bool EsImagen(ReadOnlySpan<byte> d) => EsPng(d) || EsJpg(d);

    private static bool EsPng(ReadOnlySpan<byte> d) => d.StartsWith(FirmaPng);

    private static bool EsJpg(ReadOnlySpan<byte> d) => d.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]);

    /// <summary>
    /// Recorre el archivo completo y arma la copia limpia. Vacío si algo no cuadra: ante una duda se rechaza, porque el motor que la
    /// dibuja es más tolerante y podría entender otras medidas.
    /// </summary>
    internal static ImagenMembrete? Leer(ReadOnlySpan<byte> d) => EsPng(d) ? LeerPng(d) : EsJpg(d) ? LeerJpg(d) : null;

    private static ImagenMembrete? LeerPng(ReadOnlySpan<byte> d)
    {
        var limpia = new MemoryStream(d.Length);
        limpia.Write(FirmaPng);
        var (ancho, alto) = (0u, 0u);
        for (var i = FirmaPng.Length; i + 12 <= d.Length;)
        {
            var largo = BinaryPrimitives.ReadUInt32BigEndian(d[i..]);
            if (largo > d.Length - i - 12)
                return null;
            var bloque = d.Slice(i, (int)largo + 12);
            var tipo = d.Slice(i + 4, 4);
            var primero = i == FirmaPng.Length;
            if (primero != tipo.SequenceEqual("IHDR"u8) || (primero && largo != 13))
                return null;
            if (primero)
                (ancho, alto) = (BinaryPrimitives.ReadUInt32BigEndian(bloque[8..]), BinaryPrimitives.ReadUInt32BigEndian(bloque[12..]));
            if (SeConserva(tipo))
            {
                // Con los datos dañados el motor no falla: la dibuja a medias o en blanco, y así saldría en las cartas.
                if (SumaPng(bloque[4..^4]) != BinaryPrimitives.ReadUInt32BigEndian(bloque[^4..]))
                    return null;
                limpia.Write(bloque);
            }

            if (tipo.SequenceEqual("IEND"u8))
                return ancho > int.MaxValue || alto > int.MaxValue ? null : new ImagenMembrete(limpia.ToArray(), "image/png", (int)ancho, (int)alto);
            i += bloque.Length;
        }

        return null;

        // La imagen, su transparencia y su color. Fuera quedan los textos, la fecha, los datos de la cámara y la animación.
        static bool SeConserva(ReadOnlySpan<byte> t) => t.SequenceEqual("IHDR"u8) || t.SequenceEqual("PLTE"u8) || t.SequenceEqual("tRNS"u8) || t.SequenceEqual("IDAT"u8) || t.SequenceEqual("IEND"u8)
            || t.SequenceEqual("cHRM"u8) || t.SequenceEqual("gAMA"u8) || t.SequenceEqual("iCCP"u8) || t.SequenceEqual("sBIT"u8) || t.SequenceEqual("sRGB"u8) || t.SequenceEqual("pHYs"u8);
    }

    /// <summary>La suma de control (CRC-32) que trae cada bloque de un PNG.</summary>
    internal static uint SumaPng(ReadOnlySpan<byte> datos)
    {
        var suma = uint.MaxValue;
        foreach (var b in datos)
        {
            suma ^= b;
            for (var k = 0; k < 8; k++)
                suma = (suma & 1) == 0 ? suma >> 1 : (suma >> 1) ^ 0xEDB88320;
        }

        return ~suma;
    }

    private static ImagenMembrete? LeerJpg(ReadOnlySpan<byte> d)
    {
        var limpia = new MemoryStream(d.Length);
        limpia.Write(d[..2]);
        (int Ancho, int Alto)? medidas = null;
        var girada = false;
        for (var i = 2; i + 2 <= d.Length;)
        {
            if (d[i] != 0xFF)
                return null;
            var marca = d[i + 1];
            if (marca == 0xFF)
            {
                i++;
                continue;
            }

            if (marca == 0xD9)
            {
                limpia.Write([0xFF, 0xD9]);
                return medidas is { } m ? new ImagenMembrete(limpia.ToArray(), "image/jpeg", m.Ancho, m.Alto, girada) : null;
            }

            // Solo los segmentos que traen su largo. Los demás (reinicios, relleno) no van aquí, y tomarlos por uno con largo permitía
            // esconder unas medidas falsas donde el motor no las lee.
            if (marca < 0xC0 || marca is >= 0xD0 and <= 0xD8 || i + 4 > d.Length)
                return null;
            var largo = 2 + BinaryPrimitives.ReadUInt16BigEndian(d[(i + 2)..]);
            if (largo < 4 || i + largo > d.Length)
                return null;
            var segmento = d.Slice(i, largo);
            if (marca is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                if (medidas is not null || largo < 10)
                    return null;
                medidas = (BinaryPrimitives.ReadUInt16BigEndian(segmento[7..]), BinaryPrimitives.ReadUInt16BigEndian(segmento[5..]));
            }

            girada |= marca == 0xE1 && PideGiro(segmento[4..]);
            // Tablas, medidas y datos; de los de aplicación, solo los que cambian el color (JFIF, perfil ICC y Adobe).
            var datos = segmento[4..];
            if (marca < 0xE0 || (marca == 0xE0 && datos.StartsWith("JFIF\0"u8)) || (marca == 0xE2 && datos.StartsWith("ICC_PROFILE\0"u8)) || (marca == 0xEE && datos.StartsWith("Adobe"u8)))
                limpia.Write(segmento);
            i += largo;
            if (marca != 0xDA)
                continue;

            // Después de este segmento vienen los datos de la imagen, hasta la siguiente marca que no sea un reinicio.
            var fin = i;
            while (fin + 1 < d.Length && (d[fin] != 0xFF || d[fin + 1] is 0x00 or (>= 0xD0 and <= 0xD7)))
                fin++;
            limpia.Write(d[i..fin]);
            i = fin;
        }

        return null;
    }

    /// <summary>La orientación del EXIF (etiqueta 0x0112) es distinta de la normal.</summary>
    private static bool PideGiro(ReadOnlySpan<byte> exif)
    {
        if (!exif.StartsWith("Exif\0\0"u8) || exif.Length < 14)
            return false;
        var t = exif[6..];
        var intel = t.StartsWith("II"u8);
        var inicio = Entero(t[4..], intel);
        if (inicio > t.Length - 2)
            return false;
        var tabla = t[(int)inicio..];
        for (var (n, i) = (Corto(tabla, intel), 2); n > 0 && i + 12 <= tabla.Length; n--, i += 12)
        {
            if (Corto(tabla[i..], intel) == 0x0112)
                return Corto(tabla[(i + 8)..], intel) is > 1 and <= 8;
        }

        return false;

        static ushort Corto(ReadOnlySpan<byte> x, bool intel) => intel ? BinaryPrimitives.ReadUInt16LittleEndian(x) : BinaryPrimitives.ReadUInt16BigEndian(x);
        static uint Entero(ReadOnlySpan<byte> x, bool intel) => intel ? BinaryPrimitives.ReadUInt32LittleEndian(x) : BinaryPrimitives.ReadUInt32BigEndian(x);
    }

    /// <summary>La dibuja una vez en una hoja pequeña: lo que falla aquí habría tumbado todos los documentos de la empresa.</summary>
    private static bool SePuedeDibujar(byte[] contenido)
    {
        HtmlAPdf.Inicializar();
        try
        {
            return Document.Create(d => d.Page(p =>
            {
                p.Size(100, 100);
                p.Content().Image(contenido).FitArea();
            })).GenerateImages(new ImageGenerationSettings { RasterDpi = 72 }).Any();
        }
#pragma warning disable CA1031 // El motor de PDF lanza excepciones distintas según el daño: cualquiera significa que la imagen no sirve.
        catch (Exception)
#pragma warning restore CA1031
        {
            return false;
        }
    }

    private static ReglaException Danada() => new("IMAGEN_DANADA", "La imagen está incompleta o dañada. Vuelve a exportarla y cárgala de nuevo.");
}
