using Flit.Comparendos.Api.Modulos.Marca;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Flit.Comparendos.Api.Infraestructura.Pdf;

/// <summary>
/// El membrete de un PDF de plantilla: una imagen de página completa (<see cref="Fondo"/>, el de Renting de V1, HU #13884) o las
/// bandas superior e inferior del membrete FLIT en SVG (Correos 2.0), copiadas de core-api
/// (<c>services/core-api/src/Flit.Infrastructure/Documents/Branding/Assets/membrete-hoja-{header,footer}.svg</c>) como recursos
/// embebidos en <c>Infraestructura/Pdf/Membretes/</c>, igual que en core-diagnostico.
/// </summary>
public sealed record MembretePdf(byte[]? Fondo, string? BandaSuperiorSvg, string? BandaInferiorSvg)
{
    private static readonly Lazy<MembretePdf> FlitCargado = new(() => new MembretePdf(null, Leer("membrete-hoja-header.svg"), Leer("membrete-hoja-footer.svg")));

    /// <summary>DP 2.0: las bandas de una empresa, en PNG o JPG. Puede tener una sola.</summary>
    public byte[]? BandaSuperior { get; init; }
    public byte[]? BandaInferior { get; init; }

    /// <summary>Con <see cref="Fondo"/>: el espacio que deja arriba y abajo para el texto, en centímetros. Vacío = el del fondo de Renting.</summary>
    public float? MargenSuperiorCm { get; init; }
    public float? MargenInferiorCm { get; init; }

    /// <summary>Con <see cref="Fondo"/>: hoja carta en vez de A4 (el fondo de Renting es A4).</summary>
    public bool FondoEnCarta { get; init; }

    /// <summary>Línea de texto encima de la banda inferior (dirección, teléfono, sitio web).</summary>
    public string? TextoPie { get; init; }

    /// <summary>Sale con bandas arriba o abajo y no con una imagen de página completa.</summary>
    public bool ConBandas => Fondo is not { Length: > 0 } && (BandaSuperiorSvg ?? BandaInferiorSvg ?? (object?)BandaSuperior ?? BandaInferior ?? (object?)TextoPie) is not null;

    /// <summary>Pinta la banda de arriba dentro de un espacio de ancho completo y alto fijo. Sin banda, el espacio queda en blanco.</summary>
    public void PintarSuperior(IContainer c)
    {
        if (BandaSuperior is { Length: > 0 } imagen)
            Banda(c.AlignTop(), imagen, x => x.PaddingTop(AireLogoCm, Unit.Centimetre).AlignLeft());
        else if (BandaSuperiorSvg is { } svg)
            c.AlignTop().Svg(svg);
    }

    /// <summary>Pinta la banda de abajo dentro de un espacio de ancho completo y alto fijo.</summary>
    public void PintarInferior(IContainer c)
    {
        if (BandaInferior is { Length: > 0 } imagen)
            Banda(c.AlignBottom(), imagen, x => x.PaddingBottom(AireLogoCm, Unit.Centimetre).AlignCenter());
        else if (BandaInferiorSvg is { } svg)
            c.AlignBottom().Svg(svg);
    }

    /// <summary>
    /// Arma la hoja con este membrete y devuelve dónde va el contenido: bandas de borde a borde en carta, o la imagen de página
    /// completa con sus márgenes. El encabezado y el pie del documento van dentro, sin pisar el membrete.
    /// </summary>
    public IContainer Hoja(PageDescriptor page, Action<IContainer> encabezado, Action<IContainer> pie)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (Fondo is { Length: > 0 } fondo)
        {
            page.Size(FondoEnCarta ? PageSizes.Letter : PageSizes.A4);
            page.MarginHorizontal(2.4f, Unit.Centimetre);
            page.MarginTop(MargenSuperiorCm ?? 4f, Unit.Centimetre);
            page.MarginBottom(MargenInferiorCm ?? 4.2f, Unit.Centimetre);
            page.Background().Image(fondo).FitUnproportionally();
            page.Header().Element(encabezado);
            page.Footer().Element(pie);
            return page.Content().PaddingVertical(8);
        }

        // Las bandas van de borde a borde: la hoja no tiene margen y el cuerpo se separa con su propio relleno.
        const float margen = HtmlAPdf.MargenMembreteCm;
        page.Size(PageSizes.Letter);
        page.Margin(0);
        page.Header().Column(h =>
        {
            PintarSuperior(h.Item().Height(margen, Unit.Centimetre));
            // Las bandas de FLIT ya traen su aire abajo; la imagen de una empresa puede llegar hasta el borde.
            h.Item().PaddingHorizontal(margen, Unit.Centimetre).PaddingTop(BandaSuperior is null ? 0 : 8).Element(encabezado);
        });
        page.Footer().Column(p =>
        {
            p.Item().PaddingHorizontal(margen, Unit.Centimetre).PaddingBottom(4).Element(pie);
            if (TextoPie is { Length: > 0 } texto)
                p.Item().PaddingHorizontal(margen, Unit.Centimetre).PaddingBottom(4).AlignCenter().Text(texto).FontSize(8).FontColor("#5B6B82");
            PintarInferior(p.Item().Height(margen, Unit.Centimetre));
        });
        return page.Content().PaddingHorizontal(margen, Unit.Centimetre).PaddingVertical(8);
    }

    /// <summary>Lo que un logo se separa del borde de la hoja.</summary>
    private const float AireLogoCm = 0.6f;

    /// <summary>
    /// Una imagen tan ancha como la hoja va de borde a borde. Una más corta es un logo: pegada al borde se vería cortada, así que va
    /// dentro de los márgenes del texto.
    /// </summary>
    private static void Banda(IContainer c, byte[] imagen, Func<IContainer, IContainer> logo)
    {
        if (CubreElAncho(imagen))
            c.Image(imagen).FitArea();
        else
            logo(c.PaddingHorizontal(HtmlAPdf.MargenMembreteCm, Unit.Centimetre)).Image(imagen).FitArea();
    }

    /// <summary>La banda mide 21,59 por 2,54 cm: con esa proporción o una más alargada, la imagen llena el ancho.</summary>
    internal static bool CubreElAncho(byte[] imagen) =>
        ImagenMembrete.Leer(imagen) is { Alto: > 0 } i && (double)i.Ancho / i.Alto >= 8.4;

    /// <summary>Las bandas del membrete FLIT.</summary>
    public static MembretePdf Flit => FlitCargado.Value;

    /// <summary>Un membrete de página completa en imagen.</summary>
    public static MembretePdf DeFondo(byte[] imagen) => new(imagen, null, null);

    private static string Leer(string archivo)
    {
        var asm = typeof(MembretePdf).Assembly;
        using var stream = asm.GetManifestResourceStream(asm.GetManifestResourceNames().Single(n => n.EndsWith($".Membretes.{archivo}", StringComparison.Ordinal)))!;
        using var lector = new StreamReader(stream);
        return lector.ReadToEnd();
    }
}
