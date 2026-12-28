using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Flit.Diagnostico.Api.Modulos.Reportes.Tracking;

/// <summary>Puerto del PDF genérico de Comparendos (mensaje, documento OCR). Falla con excepción: nunca devuelve un archivo parcial.</summary>
internal interface IDocumentoPdfGenerador
{
    byte[] Generar(DocumentoPdf documento, DateTimeOffset generado);
}

/// <summary>
/// Pinta un <see cref="DocumentoPdf"/> con el MISMO armazón y las mismas piezas visuales que el PDF de seguimiento del comparendo
/// (el PDF de seguimiento de core-comparendos, que no se toca): Carta vertical con membrete FLIT, ficha en recuadro, riel con una tarjeta
/// por movimiento (<see cref="PdfSvg"/>) y tablas compactas. Equivalente a <c>TrackingDocumentoPdfGenerator</c> de core-api
/// (Feature B Oleada 1), escrito con las piezas de este servicio y sin referenciar core-api. El SVG solo lleva números y colores.
/// <para>Portado de core-comparendos (<c>Infraestructura/Pdf/Documento/DocumentoPdfGenerador.cs</c>, Feature B) a core-diagnostico (vía core-ict, Feature B Oleada 5) sin referenciar esos servicios: si se corrige aquí, revisar también allá.</para>
/// </summary>
internal sealed class DocumentoPdfGenerador : IDocumentoPdfGenerador
{
    private const string Tinta = "#162744";
    private const string Muted = "#59677D";
    private const string EtiquetaTenue = "#737D8F";
    private const string FondoFicha = "#f4f8ff";
    private const string Fondo = "#EEF1F6";
    private const string Hairline = "#DFE5ED";
    private const string Rojo = "#c0262d";
    private const string Medio = "Poppins Medium";

    private const float Texto = 9f;
    private const float Separacion = 12f;
    private const float EtiquetaEnLinea = 96f;
    private const float TopeEnsureSpace = 230f;

    public byte[] Generar(DocumentoPdf documento, DateTimeOffset generado)
    {
        ArgumentNullException.ThrowIfNull(documento);
        var d = documento;
        PdfKit.Inicializar();
        var margen = PdfKit.MargenMembreteCm;

        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.Letter);
            page.Margin(0);
            page.DefaultTextStyle(t => t.FontFamily("Poppins").FontSize(Texto).FontColor(Tinta));
            page.Header().Column(h =>
            {
                h.Item().Height(margen, Unit.Centimetre).AlignTop().Svg(PdfKit.BandaSuperiorSvg);
                h.Item().PaddingHorizontal(margen, Unit.Centimetre).Column(b =>
                {
                    b.Item().Text(t => t.Span(d.Modulo).FontSize(9).FontColor(Muted));
                    b.Item().Text(t => t.Span(d.Titulo).Bold().FontSize(15));
                    b.Item().Text(t => t.Span($"{d.Referencia}  ·  Generado: {FechaColombia.FechaHora(generado)}").FontSize(9).FontColor(Muted));
                    b.Item().PaddingTop(4).LineHorizontal(0.75f).LineColor(Hairline);
                });
            });
            page.Footer().Column(pie =>
            {
                pie.Item().PaddingHorizontal(margen, Unit.Centimetre).PaddingBottom(4).Row(r =>
                {
                    r.RelativeItem().Text($"Generado por FLIT · {d.Referencia}").FontSize(7).FontColor(Muted);
                    r.AutoItem().Text(t =>
                    {
                        t.DefaultTextStyle(s => s.FontSize(7).FontColor(Muted));
                        t.CurrentPageNumber();
                        t.Span(" / ");
                        t.TotalPages();
                    });
                });
                pie.Item().Height(margen, Unit.Centimetre).AlignBottom().Svg(PdfKit.BandaInferiorSvg);
            });
            page.Content().PaddingHorizontal(margen, Unit.Centimetre).PaddingVertical(8).Column(col =>
            {
                col.Spacing(14);
                if (d.Ficha.Count > 0)
                    col.Item().Element(x => PintarFicha(x, d.Ficha));
                foreach (var s in d.Secciones)
                    PintarSeccion(col, s);
            });
        })).WithMetadata(new DocumentMetadata { Title = $"{d.Titulo} · {d.Referencia}", Author = "FLIT" }).GeneratePdf();
    }

    private static void PintarSeccion(ColumnDescriptor col, SeccionPdf s)
    {
        // El título no se queda solo al pie de una página: pide espacio para el título y un poco del contenido.
        col.Item().EnsureSpace(110).Text(s.Titulo).FontSize(11).Bold().FontColor(Tinta);
        switch (s)
        {
            case SeccionLinea l when l.Tarjetas.Count > 0:
                col.Item().Column(linea =>
                {
                    for (var i = 0; i < l.Tarjetas.Count; i++)
                    {
                        var (t, primera, ultima) = (l.Tarjetas[i], i == 0, i == l.Tarjetas.Count - 1);
                        linea.Item().Element(x => PintarTarjeta(x, t, primera, ultima));
                    }
                });
                break;
            case SeccionTabla t when t.Filas.Count > 0:
                col.Item().Element(x => PintarTabla(x, t));
                break;
            default:
                col.Item().Text(s.Vacio).FontColor(EtiquetaTenue);
                break;
        }

        if (s.Nota is { Length: > 0 } nota)
            col.Item().Text(nota).FontSize(Texto).FontColor(EtiquetaTenue);
    }

    private static void PintarFicha(IContainer c, IReadOnlyList<CampoFicha> ficha) =>
        c.Layers(l =>
        {
            l.Layer().Svg(s => PdfSvg.Recuadro(s.Width, s.Height, FondoFicha, PdfSvg.Riel, PdfSvg.RadioTarjeta));
            l.PrimaryLayer().Padding(10).Table(t =>
            {
                t.ColumnsDefinition(cols =>
                {
                    cols.RelativeColumn();
                    cols.RelativeColumn();
                    cols.RelativeColumn();
                });
                foreach (var campo in ficha)
                    t.Cell().ColumnSpan(Math.Clamp(campo.Columnas, 1u, 3u)).PaddingRight(12).PaddingBottom(6).Column(x =>
                    {
                        x.Item().Text(campo.Etiqueta).FontSize(Texto).FontFamily(Medio).FontColor(EtiquetaTenue);
                        x.Item().Text(campo.Valor).FontSize(Texto).FontFamily(Medio).FontColor(Tinta);
                    });
            });
        });

    private static void CampoEnLinea(IContainer c, string etiqueta, string valor) =>
        c.Row(r =>
        {
            r.ConstantItem(EtiquetaEnLinea).Text(etiqueta).FontSize(Texto).FontFamily(Medio).FontColor(EtiquetaTenue);
            r.RelativeItem().Text(valor).FontSize(Texto).FontFamily(Medio).FontColor(Tinta);
        });

    private static void PintarTarjeta(IContainer c, TarjetaPdf t, bool primera, bool ultima) =>
        c.EnsureSpace(Math.Min(EstimarAlto(t), TopeEnsureSpace)).Layers(l =>
        {
            l.Layer().Svg(s => PdfSvg.Fila(s.Width, s.Height, primera, ultima, t.Color, Separacion));
            l.PrimaryLayer().PaddingLeft(PdfSvg.AnchoRiel).PaddingTop(primera ? 0 : Separacion).Padding(10).Column(col =>
            {
                col.Spacing(4);
                col.Item().Row(r =>
                {
                    r.Spacing(8);
                    r.RelativeItem().Text(t.Titulo).FontSize(Texto).Bold().FontColor(PdfSvg.Azul);
                    if (t.Marca is { Length: > 0 } marca)
                        r.AutoItem().Text(marca).FontSize(8).FontFamily(Medio).FontColor(t.MarcaDeAlerta ? Rojo : EtiquetaTenue);
                });
                foreach (var campo in t.Campos)
                    col.Item().Element(x => CampoEnLinea(x, campo.Etiqueta, campo.Valor));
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
            tabla.Header(h =>
            {
                foreach (var col in t.Columnas)
                    h.Cell().Background(Fondo).Border(0.5f).BorderColor(Hairline).Padding(3).Text(col.Encabezado).FontSize(8).Bold();
            });
            foreach (var fila in t.Filas)
                for (var i = 0; i < t.Columnas.Count; i++)
                    tabla.Cell().Border(0.5f).BorderColor(Hairline).Padding(3)
                        .Text(i < fila.Count ? DocumentoPdfTexto.Presente(fila[i]) ?? DocumentoPdfTexto.Vacio : DocumentoPdfTexto.Vacio).FontSize(8);
        });

    // ── Estimación de alto (solo para EnsureSpace; prefiere pasarse poco) ──

    internal static float EstimarAlto(TarjetaPdf t)
    {
        const float linea = 12.5f;
        var ancho = (float)(PageSizes.Letter.Width - (2 * PdfKit.MargenMembreteCm * 72d / 2.54d)) - PdfSvg.AnchoRiel - 20f - EtiquetaEnLinea;
        var porLinea = Math.Max(8, (int)(ancho / (Texto * 0.55f)));
        var filas = 14f;
        foreach (var campo in t.Campos)
            filas += Math.Max(1, (int)Math.Ceiling(campo.Valor.Length / (double)porLinea)) * linea;
        return 20f + filas + (4f * (t.Campos.Count + 1)) + Separacion;
    }
}
