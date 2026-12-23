using QuestPDF.Fluent;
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
            c.AlignTop().Image(imagen).FitArea();
        else if (BandaSuperiorSvg is { } svg)
            c.AlignTop().Svg(svg);
    }

    /// <summary>Pinta la banda de abajo dentro de un espacio de ancho completo y alto fijo.</summary>
    public void PintarInferior(IContainer c)
    {
        if (BandaInferior is { Length: > 0 } imagen)
            c.AlignBottom().Image(imagen).FitArea();
        else if (BandaInferiorSvg is { } svg)
            c.AlignBottom().Svg(svg);
    }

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
