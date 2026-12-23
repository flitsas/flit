using Flit.Comparendos.Api.Infraestructura.Pdf.Seguimiento;
using QuestPDF.Drawing;
using QuestPDF.Drawing.Exceptions;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Flit.Comparendos.Api.Infraestructura.Pdf.Cartas;

/// <summary>
/// DP 2.0 (piezas S2.2 y S2.3): pinta un <see cref="DocumentoLegal"/> en hoja carta con el membrete de la empresa. Con el mismo documento y el
/// mismo membrete da siempre el mismo contenido: no lleva fecha de generación.
/// </summary>
public static class DocumentoLegalPdf
{
    private const string Tinta = "#14233D";
    private const string Fuerte = "#162744";
    private const string Tenue = "#48556B";
    private const string Destacado = "#008481";
    private const string Cielo = "#E1EAFA";
    private const string LineaCielo = "#4C85E6";
    private const string Hundida = "#EDF2FA";
    private const string Borde = "#E2E8F3";
    private const string MarcaDeAgua = "#1F162744";

    private const float Cuerpo = 10f;
    private const float Nota = 8.5f;
    private const float Micro = 7f;
    private const float MargenSinBandas = 64f;
    private const float AnchoNumero = 22f;
    private const float AltoCierre = 255f;
    private const int CaracteresPorFila = 72;

    public static byte[] Generar(DocumentoLegal documento, MembretePdf? membrete)
    {
        ArgumentNullException.ThrowIfNull(documento);
        HtmlAPdf.Inicializar();
        var d = documento;
        return Document.Create(doc => doc.Page(page =>
        {
            page.DefaultTextStyle(t => t.FontFamily("Poppins").FontSize(Cuerpo).LineHeight(1.35f).FontColor(Tinta));
            if (d.VistaPrevia)
                page.Foreground().AlignCenter().AlignMiddle().Rotate(-30).Text("VISTA PREVIA").FontSize(64).Bold().FontColor(MarcaDeAgua);
            Hoja(page, d, membrete).Column(col =>
            {
                Carta(col, d, EspacioDelCierre(membrete));
                if (d.Anexo is { } anexo)
                {
                    col.Item().PageBreak();
                    Anexo(col, anexo);
                }
            });
        })).WithMetadata(new DocumentMetadata { Title = d.Pie, Author = d.EmpresaNombre, Subject = d.Antetitulo }).GeneratePdf();
    }

    /// <summary>Tamaño, márgenes, membrete y pie. Devuelve el espacio del contenido, que nunca pisa el membrete.</summary>
    private static IContainer Hoja(PageDescriptor page, DocumentoLegal d, MembretePdf? membrete)
    {
        page.Size(PageSizes.Letter);
        if (membrete is { ConBandas: true })
        {
            const float lado = HtmlAPdf.MargenMembreteCm;
            page.Margin(0);
            membrete.PintarSuperior(page.Header().Height(lado, Unit.Centimetre));
            page.Footer().Column(pie =>
            {
                Pie(pie.Item().PaddingHorizontal(lado, Unit.Centimetre).PaddingBottom(4), d);
                if (membrete.TextoPie is { Length: > 0 } texto)
                    pie.Item().PaddingHorizontal(lado, Unit.Centimetre).PaddingBottom(4).AlignCenter().Text(texto).FontSize(8).FontColor(Tenue);
                membrete.PintarInferior(pie.Item().Height(lado, Unit.Centimetre));
            });
            return page.Content().PaddingHorizontal(lado, Unit.Centimetre).PaddingVertical(0.5f, Unit.Centimetre);
        }

        if (membrete?.Fondo is { Length: > 0 } fondo)
        {
            if (!membrete.FondoEnCarta)
                page.Size(PageSizes.A4);
            page.MarginHorizontal(2.4f, Unit.Centimetre);
            page.MarginTop(membrete.MargenSuperiorCm ?? 4f, Unit.Centimetre);
            page.MarginBottom(membrete.MargenInferiorCm ?? 4.2f, Unit.Centimetre);
            page.Background().Image(fondo).FitUnproportionally();
            Pie(page.Footer().PaddingTop(6), d);
            return page.Content();
        }

        // Sin membrete: el nombre y el NIT de la empresa que suscribe.
        page.MarginHorizontal(MargenSinBandas);
        page.MarginTop(34);
        page.MarginBottom(30);
        page.Header().BorderBottom(0.6f).BorderColor(Borde).PaddingBottom(6).Column(h =>
        {
            h.Item().Text(d.EmpresaNombre.ToUpperInvariant()).FontSize(9.5f).Bold().FontColor(Fuerte);
            h.Item().Text($"NIT {d.EmpresaNit}").FontSize(Micro + 0.5f).FontColor(Tenue);
        });
        Pie(page.Footer().PaddingTop(6), d);
        return page.Content().PaddingTop(16).PaddingBottom(8);
    }

    private static void Pie(IContainer c, DocumentoLegal d) => c.BorderTop(0.6f).BorderColor(Borde).PaddingTop(4).Row(r =>
    {
        r.RelativeItem().Text(d.Pie).FontSize(Micro).FontColor(Tenue);
        r.AutoItem().Text(t =>
        {
            t.DefaultTextStyle(s => s.FontSize(Micro).FontColor(Tenue));
            t.Span("Página ");
            t.CurrentPageNumber();
            t.Span(" de ");
            t.TotalPages();
        });
    });

    /// <summary>
    /// Lo que ocupa el cierre con su firma, o la hoja entera si el membrete deja menos: pedir más espacio del que tiene una hoja vacía
    /// impediría generar el documento.
    /// </summary>
    private static float EspacioDelCierre(MembretePdf? membrete)
    {
        if (membrete?.Fondo is not { Length: > 0 } || membrete.ConBandas)
            return AltoCierre;
        const float puntosPorCm = 72f / 2.54f, pie = 34f;
        var hoja = (membrete.FondoEnCarta ? PageSizes.Letter : PageSizes.A4).Height;
        return Math.Min(AltoCierre, hoja - ((membrete.MargenSuperiorCm ?? 4f) + (membrete.MargenInferiorCm ?? 4.2f)) * puntosPorCm - pie);
    }

    private static void Carta(ColumnDescriptor col, DocumentoLegal d, float espacioDelCierre)
    {
        Titular(col, d.Antetitulo, d.Titulo, 16f);
        Redondeado(col.Item().PaddingTop(12), Cielo, 10, c => Recuadro(c, [.. d.Datos.Where(x => x.Valor.Length > 0)]));
        col.Item().PaddingTop(20).Text(d.LugarYFecha);
        col.Item().PaddingTop(16).Text("Señores");
        col.Item().Text(d.Destinatario.ToUpperInvariant()).Bold();
        foreach (var linea in d.DatosDestinatario)
            col.Item().Text(linea);
        col.Item().PaddingTop(14).Row(r =>
        {
            r.ConstantItem(70).Text("Referencia:").Bold().FontColor(Fuerte);
            r.RelativeItem().Text(t => Justificado(t, d.Referencia));
        });
        col.Item().PaddingTop(14).Text(t => Justificado(t, d.Apertura));
        foreach (var s in d.Secciones)
            Seccion(col, s);
        // La sección del cierre va con la firma, para que nadie firme una hoja en blanco. Solo la firma es indivisible: un texto largo sigue en otra hoja.
        col.Item().EnsureSpace(espacioDelCierre).Column(todo =>
        {
            Seccion(todo, d.Cierre);
            todo.Item().ShowEntire().Column(cierre => Firmar(cierre, d.Firma));
        });
    }

    /// <summary>Los datos en una fila, o en dos si no caben: un radicado partido en dos renglones no se lee.</summary>
    private static void Recuadro(IContainer c, IReadOnlyList<(string Etiqueta, string Valor)> datos)
    {
        static int Ancho((string Etiqueta, string Valor) x) => Math.Max(14, x.Valor.Length);
        var enDos = datos.Sum(Ancho) > CaracteresPorFila;
        var porFila = enDos ? (datos.Count + 1) / 2 : datos.Count;
        c.PaddingVertical(12).Column(filas =>
        {
            filas.Spacing(10);
            foreach (var fila in datos.Chunk(porFila))
                filas.Item().Row(r =>
                {
                    foreach (var dato in fila)
                        r.RelativeItem(enDos ? 1 : Ancho(dato)).PaddingHorizontal(12).Column(x =>
                        {
                            x.Item().Text(dato.Etiqueta.ToUpperInvariant()).FontSize(Micro).Bold().FontColor(Tenue);
                            x.Item().PaddingTop(3).Text(dato.Valor).FontSize(Nota).Bold().FontColor(Fuerte);
                        });
                    for (var i = fila.Length; i < porFila; i++)
                        r.RelativeItem();
                });
        });
    }

    private static void Firmar(ColumnDescriptor cierre, FirmaLegal f)
    {
        cierre.Item().PaddingTop(16).Text(f.Despedida);
        var espacio = cierre.Item().Height(62);
        if (Imagen(f.Imagen) is { } firma)
            espacio.PaddingTop(4).Width(210).Image(firma).FitArea();
        cierre.Item().Width(230).PaddingBottom(4).LineHorizontal(0.7f).LineColor(Tinta);
        foreach (var (linea, i) in f.Lineas.Select((l, i) => (l, i)))
        {
            var texto = cierre.Item().Text(linea);
            if (i == 0)
                texto.Bold();
        }
    }

    private static void Titular(ColumnDescriptor col, string antetitulo, string titulo, float tamano)
    {
        col.Item().Text(antetitulo.ToUpperInvariant()).FontSize(Micro).Bold().FontColor(Destacado);
        col.Item().Text(titulo).FontSize(tamano).Bold().FontColor(Fuerte);
        col.Item().PaddingTop(3).Width(48).Height(4).Svg(x => SeguimientoPdfSvg.Recuadro(x.Width, x.Height, LineaCielo, LineaCielo, 2));
    }

    private static void Seccion(ColumnDescriptor col, SeccionLegal s)
    {
        // El título no se queda solo al pie de una hoja.
        col.Item().EnsureSpace(80).PaddingTop(14).Column(c =>
        {
            c.Item().BorderBottom(0.6f).BorderColor(Borde).PaddingBottom(3).Text(s.Titulo.ToUpperInvariant()).FontSize(Cuerpo + 0.5f).Bold().FontColor(Fuerte);
            foreach (var parte in s.Partes)
            {
                switch (parte)
                {
                    case ParrafoLegal p:
                        c.Item().PaddingTop(7).Text(t => Justificado(t, p.Texto));
                        break;
                    case PuntosLegal n:
                        foreach (var (punto, i) in n.Puntos.Select((x, i) => (x, i)))
                            c.Item().EnsureSpace(40).PaddingTop(6).Row(r =>
                            {
                                r.ConstantItem(AnchoNumero).Text($"{i + 1}.").Bold().FontColor(Fuerte);
                                r.RelativeItem().Text(t => Justificado(t, punto));
                            });
                        break;
                    case ArgumentoLegal a:
                        c.Item().EnsureSpace(100).PaddingTop(10).Column(x =>
                        {
                            x.Item().Text(a.Titulo).Bold();
                            x.Item().Text(a.Norma).FontSize(Nota).FontColor(Tenue);
                            foreach (var parrafo in a.Parrafos)
                                x.Item().PaddingTop(6).Text(t => Justificado(t, parrafo));
                        });
                        break;
                }
            }
        });
    }

    private static void Anexo(ColumnDescriptor col, AnexoLegal a)
    {
        Titular(col, a.Antetitulo, a.Titulo, 14f);
        foreach (var (nota, i) in a.Notas.Select((n, i) => (n, i)))
            col.Item().PaddingTop(i == 0 ? 12 : 3).Text(nota).FontSize(Nota).FontColor(Tenue);
        col.Item().PaddingTop(10).Table(t =>
        {
            Columnas(t, a);
            t.Header(h =>
            {
                foreach (var c in a.Columnas)
                    Lado(h.Cell().Background(Hundida).PaddingVertical(6).PaddingHorizontal(5), c.Derecha).Text(c.Titulo.ToUpperInvariant()).FontSize(Micro).Bold().FontColor(Tenue);
            });
            for (var i = 0; i < a.Filas.Count - 1; i++)
                Fila(t, a, a.Filas[i]);
            // La última fila y el total van en un solo bloque: el total nunca queda solo en otra hoja, y si pasa, pasa con el encabezado.
            t.Cell().ColumnSpan((uint)a.Columnas.Count).ShowEntire().Column(final =>
            {
                if (a.Filas.Count > 0)
                    final.Item().Table(ultima =>
                    {
                        Columnas(ultima, a);
                        Fila(ultima, a, a.Filas[^1]);
                    });
                if (a.Total is { Length: > 0 } total)
                    Redondeado(final.Item().PaddingTop(10).AlignRight(), Cielo, 10, c => c.PaddingVertical(5).PaddingHorizontal(14).Text(total).FontSize(Nota).Bold().FontColor(Fuerte));
            });
        });
    }

    private static void Columnas(TableDescriptor t, AnexoLegal a) => t.ColumnsDefinition(cols =>
    {
        foreach (var c in a.Columnas)
            cols.RelativeColumn(c.Peso);
    });

    private static void Fila(TableDescriptor t, AnexoLegal a, IReadOnlyList<string> fila)
    {
        for (var i = 0; i < a.Columnas.Count; i++)
        {
            var texto = Lado(t.Cell().BorderBottom(0.6f).BorderColor(Borde).PaddingVertical(4).PaddingHorizontal(5), a.Columnas[i].Derecha).Text(fila[i]).FontSize(Nota);
            if (i == 0)
                texto.Bold();
        }
    }

    /// <summary>Un recuadro de color con las esquinas redondeadas, del alto de su contenido.</summary>
    private static void Redondeado(IContainer c, string color, float radio, Action<IContainer> contenido) => c.Layers(l =>
    {
        l.Layer().Svg(x => SeguimientoPdfSvg.Recuadro(x.Width, x.Height, color, color, radio));
        contenido(l.PrimaryLayer());
    });

    private static IContainer Lado(IContainer c, bool derecha) => derecha ? c.AlignRight() : c;

    private static void Justificado(TextDescriptor t, string texto)
    {
        t.Justify();
        t.Span(texto);
    }

    private static Image? Imagen(byte[]? bytes)
    {
        if (bytes is not { Length: > 0 })
            return null;
        try
        {
            return Image.FromBinaryData(bytes);
        }
        catch (DocumentComposeException)
        {
            return null;
        }
    }
}
