using System.Globalization;

namespace Flit.Comparendos.Api.Infraestructura.Pdf.Seguimiento;

/// <summary>
/// SVG dinámico del PDF de seguimiento (riel con punto por actor y recuadros redondeados de alto variable). Solo números y
/// colores: NUNCA texto de datos (el texto va en la capa principal). QuestPDF 2024.12 no tiene esquinas redondeadas.
/// Adaptado de <c>TrackingPdfSvg</c> de core-api (PDF de tracking de Trámites).
/// </summary>
internal static class SeguimientoPdfSvg
{
    public const string Riel = "#a9c9fc";
    public const string Azul = "#1d53ff";

    public const float AnchoRiel = 24f;
    public const float CentroRiel = 8f;
    public const float PuntoY = 9f;
    public const float RadioPunto = 4.5f;
    public const float RadioHalo = 7.5f;
    public const float RadioTarjeta = 6.75f;

    private static string N(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Envolver(float w, float h, string cuerpo) =>
        $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{N(w)}\" height=\"{N(h)}\" viewBox=\"0 0 {N(w)} {N(h)}\">{cuerpo}</svg>";

    public static string Recuadro(float w, float h, string relleno, string borde, float radio)
    {
        var r = Math.Min(radio, Math.Min(w, h) / 2);
        return Envolver(w, h,
            $"<rect x=\"0.4\" y=\"0.4\" width=\"{N(Math.Max(0, w - 0.8f))}\" height=\"{N(Math.Max(0, h - 0.8f))}\" rx=\"{N(r)}\" fill=\"{relleno}\" stroke=\"{borde}\" stroke-width=\"0.75\"/>");
    }

    /// <summary>
    /// Fila de la línea de tiempo: riel, punto del color del actor (con halo) y recuadro de la tarjeta. La separación va arriba de
    /// cada tarjeta (salvo la primera) y el riel la cruza: no sobra riel al pie de la página; el riel no sobresale arriba del primer
    /// punto ni debajo del último. <paramref name="color"/> es un color del conjunto fijo de actores («#rrggbb»).
    /// </summary>
    public static string Fila(float w, float h, bool primera, bool ultima, string color, float separacion)
    {
        var top = primera ? 0 : separacion;
        var alto = Math.Max(0, h - top);
        var puntoY = top + Math.Min(PuntoY, Math.Max(RadioPunto, alto / 2));
        var y0 = primera ? puntoY : 0;
        var y1 = ultima ? puntoY : h;
        var cuerpo = $"<line x1=\"{N(CentroRiel)}\" y1=\"{N(y0)}\" x2=\"{N(CentroRiel)}\" y2=\"{N(y1)}\" stroke=\"{Riel}\" stroke-width=\"0.75\"/>"
            + $"<rect x=\"{N(AnchoRiel)}\" y=\"{N(top + 0.4f)}\" width=\"{N(Math.Max(0, w - AnchoRiel - 0.4f))}\" height=\"{N(Math.Max(0, alto - 0.8f))}\" rx=\"{N(RadioTarjeta)}\" fill=\"#FFFFFF\" stroke=\"{Riel}\" stroke-width=\"0.75\"/>"
            + $"<circle cx=\"{N(CentroRiel)}\" cy=\"{N(puntoY)}\" r=\"{N(RadioHalo)}\" fill=\"{color}\" fill-opacity=\"0.14\"/>"
            + $"<circle cx=\"{N(CentroRiel)}\" cy=\"{N(puntoY)}\" r=\"{N(RadioPunto)}\" fill=\"{color}\"/>";
        return Envolver(w, h, cuerpo);
    }
}
