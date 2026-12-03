using Flit.Infrastructure.Documents.Branding;
using Flit.Infrastructure.Documents.Reports;
using QuestPDF;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Flit.Infrastructure.Documents.Tracking;

/// <summary>Feature B — puerto del PDF genérico de tracking (LOG QX, Confirmación RUNT, historial por placa…). Falla con excepción: nunca devuelve un archivo parcial.</summary>
internal interface ITrackingDocumentoPdfGenerator
{
    byte[] Generate(TrackingDocumento documento, DateTimeOffset generado);
}

/// <summary>
/// Pinta un <see cref="TrackingDocumento"/> con el mismo armazón y las mismas piezas que el PDF de Trámites aprobado por el PO
/// (<see cref="TrackingPdfGenerator"/>): Carta vertical con membrete, ficha en recuadro, riel con una tarjeta por movimiento
/// (<see cref="TrackingPdfSvg"/>) y, para listas que no son línea de tiempo, una tabla compacta. Aquí NO se sanea ni se
/// enmascara: el texto llega listo desde el mapper de cada pantalla. El SVG solo lleva números y colores.
/// </summary>
internal sealed class TrackingDocumentoPdfGenerator : ITrackingDocumentoPdfGenerator
{
    private const string Rojo = "#c0262d";
    private const string Hairline = "#DFE5ED";
    private const string FondoEncabezado = "#EEF1F6";
    private const float TextoTabla = 7.5f;
    private const float TopeEnsureSpaceTitulo = 90f;

    static TrackingDocumentoPdfGenerator()
    {
        Settings.License = LicenseType.Community;
    }

    /// <summary>Líneas de la cabecera repetida en cada página: título y «Referencia · Generado».</summary>
    internal static IReadOnlyList<string> Cabecera(TrackingDocumento d, DateTimeOffset generado) =>
        [d.Titulo, $"{d.Referencia}  ·  Generado: {FlitDocumentDate.Format(generado)}"];

    public byte[] Generate(TrackingDocumento documento, DateTimeOffset generado)
    {
        ArgumentNullException.ThrowIfNull(documento);
        var cabecera = Cabecera(documento, generado);
        var ficha = documento.Ficha.Select(c => (c.Etiqueta, c.Valor, Math.Clamp(c.Columnas, 1u, 3u))).ToList();

        return Document.Create(doc =>
        {
            doc.Page(page =>
            {
                TabularReportPdfGenerator.ConfigurePage(page, landscape: false, header =>
                {
                    header.Item().Text(t => t.Span(documento.Modulo).FontSize(9).FontColor(Color.FromHex(TrackingPdfGenerator.Muted)));
                    header.Item().Text(t => t.Span(cabecera[0]).Bold().FontSize(15));
                    header.Item().Text(t => t.Span(cabecera[1]).FontSize(9).FontColor(Color.FromHex(TrackingPdfGenerator.Muted)));
                }, footer => footer.Span(documento.Referencia));

                page.Content().PaddingHorizontal(FlitDocumentTheme.MarginCm, Unit.Centimetre).PaddingVertical(8).Column(col =>
                {
                    col.Spacing(12);
                    if (ficha.Count > 0)
                        col.Item().Element(c => TrackingPdfGenerator.PintarFicha(c, ficha));
                    foreach (var seccion in documento.Secciones)
                        col.Item().Element(c => PintarSeccion(c, seccion));
                });
            });
        }).GeneratePdf();
    }

    private static void PintarSeccion(IContainer c, SeccionDocumento s) =>
        c.Column(col =>
        {
            col.Spacing(8);
            // El título no queda huérfano al pie de una página: pide espacio para él y el comienzo de la sección.
            col.Item().EnsureSpace(TopeEnsureSpaceTitulo).Text(s.Titulo).FontSize(11).Bold().FontColor(Color.FromHex(TrackingPdfGenerator.Tinta));
            switch (s)
            {
                case SeccionLinea l when l.Tarjetas.Count > 0:
                    col.Item().Column(linea =>
                    {
                        for (var i = 0; i < l.Tarjetas.Count; i++)
                        {
                            var (t, primera, ultima) = (l.Tarjetas[i], i == 0, i == l.Tarjetas.Count - 1);
                            var vigente = l.MarcarVigente && ultima;
                            linea.Item().Element(x => PintarTarjeta(x, t, primera, ultima, vigente));
                        }
                    });
                    break;
                case SeccionTabla t when t.Filas.Count > 0:
                    col.Item().Element(x => PintarTabla(x, t));
                    break;
                default:
                    col.Item().Text(s.Vacio).FontSize(TrackingPdfGenerator.Texto).FontColor(Color.FromHex(TrackingPdfGenerator.EtiquetaTenue));
                    break;
            }

            if (s.Nota is { Length: > 0 } nota)
                col.Item().Text(nota).FontSize(TrackingPdfGenerator.Texto).FontColor(Color.FromHex(TrackingPdfGenerator.EtiquetaTenue));
        });

    private static void PintarTarjeta(IContainer c, TarjetaDocumento t, bool primera, bool ultima, bool vigente) =>
        c.EnsureSpace(Math.Min(EstimarAlto(t, vigente), TrackingPdfGenerator.TopeEnsureSpace)).Layers(l =>
        {
            var relleno = t.Atenuada ? TrackingPdfGenerator.FondoFicha : "#FFFFFF";
            l.Layer().Svg(s => TrackingPdfSvg.Fila(s.Width, s.Height, primera, ultima, vigente, TrackingPdfGenerator.Separacion, relleno));
            l.PrimaryLayer().PaddingLeft(TrackingPdfSvg.AnchoRiel).PaddingTop(primera ? 0 : TrackingPdfGenerator.Separacion).Padding(10).Column(col =>
            {
                col.Spacing(4);
                col.Item().Row(r =>
                {
                    r.Spacing(8);
                    r.RelativeItem().AlignMiddle().Text(t.Titulo).FontSize(TrackingPdfGenerator.Texto).Bold().FontColor(Color.FromHex(TrackingPdfSvg.Azul));
                    if (t.Marca is { Length: > 0 } marca)
                        r.AutoItem().AlignMiddle().Text(marca).FontSize(8).FontFamily(FlitDocumentTheme.FontMedium)
                            .FontColor(Color.FromHex(t.MarcaDeAlerta ? Rojo : TrackingPdfGenerator.EtiquetaTenue));
                    if (vigente)
                        r.AutoItem().Element(TrackingPdfGenerator.PintarVigente);
                });
                foreach (var campo in t.Campos)
                    col.Item().Element(x => TrackingPdfGenerator.CampoEnLinea(x, campo.Etiqueta, campo.Valor));
            });
        });

    private static void PintarTabla(IContainer c, SeccionTabla t) =>
        c.Table(tabla =>
        {
            tabla.ColumnsDefinition(cols =>
            {
                foreach (var col in t.Columnas)
                    cols.RelativeColumn(col.Peso);
            });
            // El encabezado se repite en cada página.
            tabla.Header(h =>
            {
                foreach (var col in t.Columnas)
                    h.Cell().Background(Color.FromHex(FondoEncabezado)).Border(0.5f).BorderColor(Color.FromHex(Hairline)).Padding(3)
                        .Text(col.Encabezado).FontSize(TextoTabla).FontFamily(FlitDocumentTheme.FontMedium).FontColor(Color.FromHex(TrackingPdfGenerator.Tinta));
            });
            foreach (var fila in t.Filas)
                for (var i = 0; i < t.Columnas.Count; i++)
                {
                    var valor = i < fila.Count ? TrackingDocumentoTexto.Presente(fila[i]) ?? TrackingDocumentoTexto.Vacio : TrackingDocumentoTexto.Vacio;
                    tabla.Cell().Border(0.5f).BorderColor(Color.FromHex(Hairline)).Padding(3)
                        .Text(valor).FontSize(TextoTabla).FontColor(Color.FromHex(TrackingPdfGenerator.Tinta));
                }
        });

    // ── Estimación de alto (solo para EnsureSpace; prefiere pasarse poco) ──

    internal static float EstimarAlto(TarjetaDocumento t, bool vigente)
    {
        const float linea = 12.5f;
        var anchoValor = TrackingPdfGenerator.AnchoTexto - TrackingPdfGenerator.EtiquetaEnLinea;
        var anchoTitulo = TrackingPdfGenerator.AnchoTexto - (vigente ? 70f : 0f) - (t.Marca is null ? 0f : 90f);
        var filas = Math.Max(1, TrackingPdfGenerator.Lineas(t.Titulo, TrackingPdfGenerator.Texto * 1.1f, anchoTitulo)) * 12f;
        foreach (var campo in t.Campos)
            filas += Math.Max(1, TrackingPdfGenerator.Lineas(campo.Valor, TrackingPdfGenerator.Texto, anchoValor)) * linea;
        return 20f + filas + (4f * (t.Campos.Count + 1)) + TrackingPdfGenerator.Separacion;
    }
}
