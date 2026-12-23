using System.Buffers.Binary;
using Flit.Comparendos.Api.Infraestructura.Pdf;
using Flit.Comparendos.Api.Plataforma;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace Flit.Comparendos.Api.Modulos.Marca;

/// <summary>Una imagen que sí se puede usar en un membrete: el tipo sale de sus bytes y no de lo que dijo el navegador.</summary>
internal sealed record ImagenMembrete(byte[] Contenido, string ContentType, int Ancho, int Alto)
{
    public const int MaximoBytes = 400 * 1024;
    public const int MaximoLado = 5000;
    public const int MaximoPixeles = 6_000_000;

    /// <summary>Ancho sobre alto de una hoja carta. Una hoja completa de otra proporción se vería estirada.</summary>
    private const double ProporcionCarta = 8.5 / 11;

    private static ReadOnlySpan<byte> FirmaPng => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Comprueba peso, tipo, medidas y que de verdad se pueda dibujar en un PDF. Lanza <see cref="ReglaException"/> si no sirve.</summary>
    public static ImagenMembrete Validar(byte[] contenido, bool hojaCompleta)
    {
        ArgumentNullException.ThrowIfNull(contenido);
        if (contenido.Length is 0 or > MaximoBytes)
            throw new ReglaException("IMAGEN_PESO_INVALIDO", "La imagen debe pesar máximo 400 KB. Redúcela y vuelve a cargarla.");
        var tipo = TipoDe(contenido) ?? throw new ReglaException("IMAGEN_TIPO_INVALIDO", "La imagen debe ser PNG o JPG.");
        if (Medidas(contenido, tipo) is not (> 0 and var ancho, > 0 and var alto))
            throw Danada();
        if (ancho > MaximoLado || alto > MaximoLado || (long)ancho * alto > MaximoPixeles)
            throw new ReglaException("IMAGEN_MEDIDAS_INVALIDAS", $"La imagen mide {ancho} por {alto} píxeles. Redúcela a máximo 5.000 por lado, y que ancho por alto no pase de 6 millones.");
        if (hojaCompleta && Math.Abs(((double)ancho / alto / ProporcionCarta) - 1) > 0.03)
            throw new ReglaException("IMAGEN_PROPORCION_INVALIDA", "La imagen de página completa debe tener la proporción de una hoja carta vertical (21,6 por 27,9 cm).");
        if (!SePuedeDibujar(contenido))
            throw Danada();
        return new ImagenMembrete(contenido, tipo, ancho, alto);
    }

    /// <summary>PNG o JPG por sus primeros bytes.</summary>
    public static string? TipoDe(ReadOnlySpan<byte> contenido) =>
        contenido.StartsWith(FirmaPng) ? "image/png"
        : contenido.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? "image/jpeg"
        : null;

    /// <summary>Ancho y alto declarados en el encabezado; vacío si está incompleto. Se leen antes de abrir la imagen: una de pocos KB puede declarar miles de millones de píxeles.</summary>
    public static (int Ancho, int Alto)? Medidas(ReadOnlySpan<byte> d, string tipo)
    {
        if (tipo == "image/png")
        {
            if (d.Length < 24 || !d[12..16].SequenceEqual("IHDR"u8))
                return null;
            var (ancho, alto) = (BinaryPrimitives.ReadUInt32BigEndian(d[16..]), BinaryPrimitives.ReadUInt32BigEndian(d[20..]));
            return ancho > int.MaxValue || alto > int.MaxValue ? null : ((int)ancho, (int)alto);
        }

        // JPG: se recorren los segmentos hasta el que declara el tamaño del cuadro (SOF).
        for (var i = 2; i + 9 <= d.Length;)
        {
            if (d[i] != 0xFF)
                return null;
            var marca = d[i + 1];
            if (marca == 0xFF)
            {
                i++;
                continue;
            }

            if (marca is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
                return (BinaryPrimitives.ReadUInt16BigEndian(d[(i + 7)..]), BinaryPrimitives.ReadUInt16BigEndian(d[(i + 5)..]));
            i += 2 + BinaryPrimitives.ReadUInt16BigEndian(d[(i + 2)..]);
        }

        return null;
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
