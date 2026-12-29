using System.Globalization;

namespace Flit.Diagnostico.Api.Modulos.Reportes.Tracking;

/// <summary>
/// SVG dinámico del PDF de seguimiento (riel con punto por actor y recuadros redondeados de alto variable). Solo números y
/// colores: NUNCA texto de datos (el texto va en la capa principal). QuestPDF 2024.12 no tiene esquinas redondeadas.
/// Adaptado de <c>TrackingPdfSvg</c> de core-api (PDF de tracking de Trámites).
/// <para>Portado de core-comparendos (<c>Infraestructura/Pdf/Seguimiento/SeguimientoPdfSvg.cs</c>, Feature B) a core-diagnostico (vía core-ict, Feature B Oleada 5) sin referenciar esos servicios: si se corrige aquí, revisar también allá.</para>
/// </summary>
internal static class PdfSvg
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
        // El riel es un rectángulo fino, no un trazo: un trazo con tope dejaba un pixel oscuro al final del riel en el pie de página.
        var cuerpo = $"<rect x=\"{N(CentroRiel - 0.375f)}\" y=\"{N(y0)}\" width=\"0.75\" height=\"{N(Math.Max(0, y1 - y0))}\" fill=\"{Riel}\"/>"
            + $"<rect x=\"{N(AnchoRiel)}\" y=\"{N(top + 0.4f)}\" width=\"{N(Math.Max(0, w - AnchoRiel - 0.4f))}\" height=\"{N(Math.Max(0, alto - 0.8f))}\" rx=\"{N(RadioTarjeta)}\" fill=\"#FFFFFF\" stroke=\"{Riel}\" stroke-width=\"0.75\"/>"
            + $"<circle cx=\"{N(CentroRiel)}\" cy=\"{N(puntoY)}\" r=\"{N(RadioHalo)}\" fill=\"{color}\" fill-opacity=\"0.14\"/>"
            + $"<circle cx=\"{N(CentroRiel)}\" cy=\"{N(puntoY)}\" r=\"{N(RadioPunto)}\" fill=\"{color}\"/>";
        return Envolver(w, h, cuerpo);
    }
}
