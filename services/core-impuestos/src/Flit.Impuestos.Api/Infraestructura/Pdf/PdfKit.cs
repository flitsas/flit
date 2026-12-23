using QuestPDF.Drawing;
using QuestPDF.Infrastructure;

namespace Flit.Impuestos.Api.Infraestructura.Pdf;

/// <summary>
/// Base de los PDF de core-impuestos (Feature B): licencia Community de QuestPDF, fuentes Poppins embebidas (registradas UNA vez, con
/// candado ante peticiones concurrentes) y las bandas del membrete FLIT en SVG.
/// <para>Portado de core-comparendos (<c>Infraestructura/Pdf/HtmlAPdf.Inicializar</c> y <c>MembretePdf</c>, Feature B), que las copió
/// de core-api (<c>Flit.Infrastructure/Documents/Branding</c>). No referencia esos servicios.</para>
/// </summary>
public static class PdfKit
{
    /// <summary>Alto de las bandas del membrete y margen lateral, en centímetros.</summary>
    public const float MargenMembreteCm = 2.54f;

    private static readonly object Candado = new();
    private static volatile bool _listo;
    private static readonly Lazy<string> Superior = new(() => Leer("membrete-hoja-header.svg"));
    private static readonly Lazy<string> Inferior = new(() => Leer("membrete-hoja-footer.svg"));

    public static string BandaSuperiorSvg => Superior.Value;

    public static string BandaInferiorSvg => Inferior.Value;

    /// <summary>Registra la licencia y las fuentes una sola vez; un segundo hilo espera a que el primero termine.</summary>
    public static void Inicializar()
    {
        if (_listo)
            return;
        lock (Candado)
        {
            if (_listo)
                return;
            QuestPDF.Settings.License = LicenseType.Community;
            var asm = typeof(PdfKit).Assembly;
            foreach (var nombre in asm.GetManifestResourceNames().Where(n => n.Contains(".Fuentes.", StringComparison.Ordinal) && n.EndsWith(".ttf", StringComparison.Ordinal)))
            {
                using var stream = asm.GetManifestResourceStream(nombre)!;
                FontManager.RegisterFont(stream);
            }

            _listo = true;
        }
    }

    private static string Leer(string archivo)
    {
        var asm = typeof(PdfKit).Assembly;
        using var stream = asm.GetManifestResourceStream(asm.GetManifestResourceNames().Single(n => n.EndsWith($".Membretes.{archivo}", StringComparison.Ordinal)))!;
        using var lector = new StreamReader(stream);
        return lector.ReadToEnd();
    }
}
