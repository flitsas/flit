using System.Globalization;

namespace Flit.Infrastructure.Documents.Tracking;

/// <summary>
/// SVG dinámico del PDF de tracking (riel, punto, recuadro redondeado de alto variable, píldora «Vigente»). Lleva solo números y
/// colores: NUNCA texto de datos (el texto va en la capa principal). QuestPDF 2024.12 no tiene esquinas redondeadas.
/// </summary>
internal static class TrackingPdfSvg
{
    public const string Riel = "#a9c9fc";
    public const string Azul = "#1d53ff";
    public const string AzulHalo = "#557eff";
    public const string Turquesa = "#00dbd5";
    public const string VerdeBorde = "#8cc63f";
    public const string VerdeFondo = "#f4f9ec";

    public const float AnchoRiel = 24f;     // columna del riel
    public const float CentroRiel = 8f;     // x del riel y del punto
    public const float PuntoY = 9f;         // centro del punto desde el borde superior de la tarjeta
    public const float RadioPunto = 4.5f;   // 12 px de diámetro
    public const float RadioHalo = 7.5f;    // +4 px de halo
    public const float RadioTarjeta = 6.75f; // 9 px

    private static string N(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Envolver(float w, float h, string cuerpo) =>
        $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{N(w)}\" height=\"{N(h)}\" viewBox=\"0 0 {N(w)} {N(h)}\">{cuerpo}</svg>";

    /// <summary>Recuadro redondeado con relleno y borde (ficha y bloque de documento).</summary>
    public static string Recuadro(float w, float h, string relleno, string borde, float radio)
    {
        var r = Math.Min(radio, Math.Min(w, h) / 2);
        return Envolver(w, h,
            $"<rect x=\"0.4\" y=\"0.4\" width=\"{N(Math.Max(0, w - 0.8f))}\" height=\"{N(Math.Max(0, h - 0.8f))}\" rx=\"{N(r)}\" fill=\"{relleno}\" stroke=\"{borde}\" stroke-width=\"0.75\"/>");
    }

    /// <summary>
    /// Fila completa: riel vertical, punto con halo y recuadro de la tarjeta. La separación va ARRIBA de cada tarjeta (salvo la
    /// primera) y el riel la cruza: no sobra un tramo al pie de la página y al abrir página el riel entra continuo hasta el punto.
    /// El riel no sobresale arriba del primer punto ni debajo del último. <paramref name="relleno"/> (Feature B) tiñe la tarjeta;
    /// por defecto blanco, como en Trámites.
    /// </summary>
    public static string Fila(float w, float h, bool primera, bool ultima, bool vigente, float separacion, string relleno = "#FFFFFF")
    {
        var top = primera ? 0 : separacion;
        var alto = Math.Max(0, h - top);
        var puntoY = top + Math.Min(PuntoY, Math.Max(RadioPunto, alto / 2));
        var y0 = primera ? puntoY : 0;
        var y1 = ultima ? puntoY : h;
        var color = vigente ? Turquesa : Azul;
        var halo = vigente ? Turquesa : AzulHalo;
        var opacidad = vigente ? "0.25" : "0.10";
        var cuerpo = $"<line x1=\"{N(CentroRiel)}\" y1=\"{N(y0)}\" x2=\"{N(CentroRiel)}\" y2=\"{N(y1)}\" stroke=\"{Riel}\" stroke-width=\"0.75\"/>"
            + $"<rect x=\"{N(AnchoRiel)}\" y=\"{N(top + 0.4f)}\" width=\"{N(Math.Max(0, w - AnchoRiel - 0.4f))}\" height=\"{N(Math.Max(0, alto - 0.8f))}\" rx=\"{N(RadioTarjeta)}\" fill=\"{relleno}\" stroke=\"{Riel}\" stroke-width=\"0.75\"/>"
            + $"<circle cx=\"{N(CentroRiel)}\" cy=\"{N(puntoY)}\" r=\"{N(RadioHalo)}\" fill=\"{halo}\" fill-opacity=\"{opacidad}\"/>"
            + $"<circle cx=\"{N(CentroRiel)}\" cy=\"{N(puntoY)}\" r=\"{N(RadioPunto)}\" fill=\"{color}\"/>";
        return Envolver(w, h, cuerpo);
    }

    /// <summary>Píldora «Vigente»: borde y relleno verdes, punto a la izquierda y punta de flecha a la derecha.</summary>
    public static string Pildora(float w, float h)
    {
        var r = h / 2;
        var punta = Math.Min(6f, w / 4);
        var ruta = $"M {N(r)} 0.4 H {N(w - punta)} L {N(w - 0.4f)} {N(h / 2)} L {N(w - punta)} {N(h - 0.4f)} H {N(r)} "
            + $"A {N(r - 0.4f)} {N(r - 0.4f)} 0 0 1 {N(r)} 0.4 Z";
        return Envolver(w, h,
            $"<path d=\"{ruta}\" fill=\"{VerdeFondo}\" stroke=\"{VerdeBorde}\" stroke-width=\"0.75\"/>"
            + $"<circle cx=\"{N(r + 1)}\" cy=\"{N(h / 2)}\" r=\"2.7\" fill=\"{VerdeBorde}\"/>");
    }
}
