using Flit.Comparendos.Api.Infraestructura.Pdf.Seguimiento;
using Flit.Comparendos.Api.Modulos.Plantillas;
using Flit.Comparendos.Domain.Modelo;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Flit.Comparendos.Api.Infraestructura.Pdf.InformeGerencial;

/// <summary>
/// Informe gerencial de comparendos en PDF (Epic #14971, Feature #14974; sección 5 del prototipo). Tres bloques que empiezan cada
/// uno en su página: portada (frase, 8 indicadores y «Lo que hay que saber»), «Cómo evoluciona» (serie por fecha de infracción,
/// deuda por organismo y calendario legal) y «Gestión jurídica» (tablas). Las gráficas se dibujan con elementos de QuestPDF, no con
/// SVG: el texto va siempre en Poppins y se puede copiar. El SVG solo pone el recuadro redondeado de las tarjetas.
/// FLIT: carta con las bandas del membrete. Renting: su membrete de página completa, en A4 como <see cref="HtmlAPdf"/> (la imagen
/// es A4 y en carta se estiraría). Falla con excepción: nunca devuelve un archivo parcial.
/// </summary>
public sealed class InformeGerencialPdfGenerador
{
    // Kit FLIT (los mismos de SeguimientoPdfGenerador y del prototipo).
    private const string Tinta = "#162744";
    private const string Muted = "#546b7d";
    private const string Azul = "#1d53ff";
    private const string Relleno = "#557eff";
    private const string Borde = "#a9c9fc";
    private const string FondoTarjeta = "#f4f8ff";
    private const string FondoEncabezado = "#e6f0ff";
    private const string Pista = "#e1ebfb";
    private const string Hairline = "#DFE5ED";
    private const string Alerta = "#bd3a00";
    private const string Caducan = "#f9ac00";
    private const string Prescriben = "#bd3a00";
    private const string Medio = "Poppins Medium";

    private const float Texto = 9f;
    private const float AltoGrafica = 96f;

    public byte[] Generar(InformeGerencialContenido c)
    {
        ArgumentNullException.ThrowIfNull(c);
        HtmlAPdf.Inicializar();
        var membrete = c.Renting ? ServicioPlantillas.Membrete(ConjuntoPlantillas.Renting) : MembretePdf.Flit;
        var margen = HtmlAPdf.MargenMembreteCm;

        return Document.Create(doc => doc.Page(page =>
        {
            page.DefaultTextStyle(t => t.FontFamily("Poppins").FontSize(Texto).FontColor(Tinta));
            IContainer contenido;
            if (membrete.Fondo is { Length: > 0 } fondo)
            {
                // Renting: el membrete de página completa trae su logo y su pie; el encabezado y la numeración van dentro de los márgenes.
                page.Size(PageSizes.A4);
                page.MarginHorizontal(2.4f, Unit.Centimetre);
                page.MarginTop(4f, Unit.Centimetre);
                page.MarginBottom(4.2f, Unit.Centimetre);
                page.Background().Image(fondo).FitUnproportionally();
                page.Header().Element(x => PintarEncabezado(x, c));
                page.Footer().Element(x => PintarPie(x, c));
                contenido = page.Content().PaddingVertical(8);
            }
            else
            {
                // FLIT: las bandas van de borde a borde; la hoja no tiene margen y el cuerpo se separa con su propio relleno.
                page.Size(PageSizes.Letter);
                page.Margin(0);
                page.Header().Column(h =>
                {
                    h.Item().Height(margen, Unit.Centimetre).AlignTop().Svg(membrete.BandaSuperiorSvg!);
                    h.Item().PaddingHorizontal(margen, Unit.Centimetre).Element(x => PintarEncabezado(x, c));
                });
                page.Footer().Column(p =>
                {
                    p.Item().PaddingHorizontal(margen, Unit.Centimetre).PaddingBottom(4).Element(x => PintarPie(x, c));
                    p.Item().Height(margen, Unit.Centimetre).AlignBottom().Svg(membrete.BandaInferiorSvg!);
                });
                contenido = page.Content().PaddingHorizontal(margen, Unit.Centimetre).PaddingVertical(8);
            }

            contenido.Column(col =>
            {
                col.Spacing(12);
                Portada(col, c);
                col.Item().PageBreak();
                Evolucion(col, c);
                col.Item().PageBreak();
                GestionJuridica(col, c);
            });
        })).WithMetadata(new DocumentMetadata { Title = $"Informe gerencial de comparendos · {c.Empresa}", Author = c.Renting ? c.Empresa : "FLIT · Gestión de Comparendos" })
          .GeneratePdf();
    }

    private static void PintarEncabezado(IContainer x, InformeGerencialContenido c) =>
        x.Column(b =>
        {
            b.Item().Text("Informe gerencial de comparendos").Bold().FontSize(15).FontColor(Azul);
            b.Item().Text(c.Alcance).FontSize(9).FontColor(Muted);
            b.Item().PaddingTop(4).LineHorizontal(0.75f).LineColor(Hairline);
        });

    private static void PintarPie(IContainer x, InformeGerencialContenido c) =>
        x.Row(r =>
        {
            // Un nombre de empresa largo no empuja la fecha ni la página: se corta en una línea.
            r.RelativeItem().PaddingRight(12).Text(c.Empresa).FontSize(7).FontColor(Muted).ClampLines(1);
            r.AutoItem().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontSize(7).FontColor(Muted));
                t.Span($"Generado el {c.Generado} · Página ");
                t.CurrentPageNumber();
                t.Span(" de ");
                t.TotalPages();
            });
        });

    private static void Titulo(ColumnDescriptor col, string titulo, string? lectura = null)
    {
        col.Item().EnsureSpace(120).Column(t =>
        {
            t.Item().Text(titulo).FontSize(12).Bold().FontColor(Tinta);
            if (lectura is not null)
                t.Item().PaddingTop(2).Text(lectura).FontSize(8.5f).FontColor(Muted);
        });
    }

    private static void Vacio(ColumnDescriptor col, string frase) => col.Item().Text(frase).FontColor(Muted);

    // ── Portada ────────────────────────────────────────────────────────────

    private static void Portada(ColumnDescriptor col, InformeGerencialContenido c)
    {
        col.Item().Text(c.Frase).FontSize(11).LineHeight(1.35f);
        col.Item().Table(t =>
        {
            t.ColumnsDefinition(d =>
            {
                for (var i = 0; i < 4; i++)
                    d.RelativeColumn();
            });
            foreach (var k in c.Indicadores)
                t.Cell().Padding(3).Element(x => Tarjeta(x, k));
        });

        Titulo(col, "Lo que hay que saber", c.Hallazgos.Count == 0 ? null : "Ordenado por lo que más dinero o riesgo representa.");
        if (c.Hallazgos.Count == 0)
        {
            Vacio(col, InformeGerencialConstructor.SinHallazgos);
            return;
        }

        col.Item().Column(l =>
        {
            l.Spacing(8);
            for (var i = 0; i < c.Hallazgos.Count; i++)
            {
                var (h, n) = (c.Hallazgos[i], i + 1);
                l.Item().ShowEntire().Row(r =>
                {
                    r.ConstantItem(16).Text($"{n}.").FontColor(Muted);
                    r.ConstantItem(62).Text(h.Cifra).FontSize(13).Bold().FontColor(h.Alerta ? Alerta : Azul);
                    r.RelativeItem().Column(x =>
                    {
                        x.Item().Text(h.Titulo).FontFamily(Medio).FontSize(9.5f);
                        x.Item().Text(h.Detalle).FontSize(8.5f).FontColor(Muted);
                    });
                });
            }
        });
    }

    private static void Tarjeta(IContainer x, Indicador k) =>
        x.Layers(l =>
        {
            l.Layer().Svg(s => SeguimientoPdfSvg.Recuadro(s.Width, s.Height, FondoTarjeta, Borde, 5f));
            l.PrimaryLayer().PaddingVertical(7).PaddingHorizontal(8).Column(col =>
            {
                col.Item().Text(k.Etiqueta).FontSize(7.5f).FontFamily(Medio).FontColor(Muted);
                col.Item().Text(k.Valor).FontSize(14).Bold().FontColor(k.Alerta ? Alerta : Azul);
                col.Item().Text(k.Nota).FontSize(7).FontColor(Muted);
            });
        });

    // ── Cómo evoluciona ────────────────────────────────────────────────────

    private static void Evolucion(ColumnDescriptor col, InformeGerencialContenido c)
    {
        Titulo(col, "Cómo evoluciona", c.Serie.Count == 0 ? null : c.LecturaSerie);
        if (c.Serie.Count == 0)
            Vacio(col, InformeGerencialConstructor.SinSerie);
        else
            col.Item().ShowEntire().Element(x => Columnas(x, c.Serie));

        Titulo(col, "Dónde está la deuda", c.Organismos.Count == 0 ? null : c.LecturaOrganismos);
        if (c.Organismos.Count == 0)
            Vacio(col, InformeGerencialConstructor.SinOrganismos);
        else
            col.Item().Column(l =>
            {
                l.Spacing(6);
                foreach (var b in c.Organismos)
                    l.Item().ShowEntire().Element(x => BarraHorizontal(x, b.Etiqueta, b.Texto, [(b.Proporcion, Relleno)], 200, 140));
            });

        Titulo(col, "Calendario legal", c.LecturaCalendario);
        if (c.Calendario.Count == 0)
            return;
        col.Item().Row(r =>
        {
            r.Spacing(12);
            r.AutoItem().Element(x => Leyenda(x, Caducan, "Caducan (un año sin decisión)"));
            r.AutoItem().Element(x => Leyenda(x, Prescriben, "Prescriben (tres años sin cobro)"));
        });
        col.Item().Column(l =>
        {
            l.Spacing(6);
            foreach (var m in c.Calendario)
            {
                var total = m.Caducan + m.Prescriben;
                var pc = total == 0 ? 0 : m.Proporcion * m.Caducan / total;
                var pp = total == 0 ? 0 : m.Proporcion * m.Prescriben / total;
                l.Item().ShowEntire().Element(x => BarraHorizontal(x, m.Mes,
                    total == 0 ? "Ninguno" : $"{InformeFormato.Miles(m.Caducan)} caducan · {InformeFormato.Miles(m.Prescriben)} prescriben{(m.Valor is { } v ? $" · {InformeFormato.Pesos(v)}" : "")}",
                    [(pc, Caducan), (pp, Prescriben)], 60, 190));
            }
        });
    }

    private static void Columnas(IContainer x, IReadOnlyList<ColumnaMes> serie)
    {
        var max = Math.Max(1, serie.Max(m => m.Medida));
        x.Row(r =>
        {
            r.Spacing(4);
            foreach (var m in serie)
            {
                var alto = Math.Max(1f, (float)m.Medida / max * (AltoGrafica - 14));
                r.RelativeItem().Column(col =>
                {
                    col.Item().Height(AltoGrafica).AlignBottom().Column(b =>
                    {
                        b.Item().AlignCenter().Text(InformeFormato.NumeroCorto(m.Medida)).FontSize(7).FontColor(m.Destacada ? Azul : Muted).Bold();
                        b.Item().Height(alto).Background(m.Destacada ? Azul : Borde);
                    });
                    col.Item().PaddingTop(3).AlignCenter().Text(m.Mes).FontSize(7).FontColor(m.Destacada ? Tinta : Muted);
                });
            }
        });
    }

    /// <summary>Etiqueta a la izquierda, barra (uno o más tramos sobre una pista) y cifra a la derecha.</summary>
    private static void BarraHorizontal(IContainer x, string etiqueta, string texto, IReadOnlyList<(decimal Proporcion, string Color)> tramos, float anchoEtiqueta, float anchoTexto) =>
        x.Row(r =>
        {
            r.ConstantItem(anchoEtiqueta).Text(etiqueta).FontSize(8.5f).ClampLines(1);
            r.RelativeItem().PaddingHorizontal(6).PaddingTop(3).Height(8).Row(b =>
            {
                var usado = 0m;
                foreach (var (p, color) in tramos.Where(t => t.Proporcion > 0))
                {
                    b.RelativeItem((float)p).Background(color);
                    usado += p;
                }
                if (usado < 1)
                    b.RelativeItem((float)(1 - usado)).Background(Pista);
            });
            r.ConstantItem(anchoTexto).AlignRight().Text(texto).FontSize(8.5f).FontFamily(Medio);
        });

    private static void Leyenda(IContainer x, string color, string texto) =>
        x.Row(r =>
        {
            r.ConstantItem(8).PaddingTop(2.5f).Height(8).Background(color);
            r.AutoItem().PaddingLeft(4).Text(texto).FontSize(7.5f).FontColor(Muted);
        });

    // ── Gestión jurídica ───────────────────────────────────────────────────

    private static void GestionJuridica(ColumnDescriptor col, InformeGerencialContenido c)
    {
        Titulo(col, "Gestión jurídica", c.LecturaJuridica);
        if (c.Juridica.Filas.Count > 0)
            col.Item().Element(x => Tabla(x, c.Juridica));

        Seccion(col, "Tipologías alegadas", "Cuántos derechos de petición alegaron cada tipología, por cuánto valor y cuántos salieron favorables.", c.Tipologias, InformeGerencialConstructor.SinTipologias);
        Seccion(col, "Placas con más deuda", "Ordenadas por valor pendiente.", c.Placas, InformeGerencialConstructor.SinPlacas);
        Seccion(col, "Infracciones más costosas", "Las que más deuda suman.", c.Infracciones, InformeGerencialConstructor.SinInfracciones);
    }

    private static void Seccion(ColumnDescriptor col, string titulo, string lectura, TablaInforme tabla, string vacio)
    {
        if (tabla.Filas.Count == 0)
        {
            Titulo(col, titulo);
            Vacio(col, vacio);
            return;
        }

        // Con el tope de filas, una tabla cabe en media página: título, lectura y tabla van juntos, sin dejar filas sueltas en otra hoja.
        col.Item().ShowEntire().Column(s =>
        {
            s.Spacing(6);
            s.Item().Text(titulo).FontSize(12).Bold().FontColor(Tinta);
            s.Item().Text(lectura).FontSize(8.5f).FontColor(Muted);
            s.Item().Element(x => Tabla(x, tabla));
        });
    }

    private static void Tabla(IContainer x, TablaInforme t) =>
        x.Table(tabla =>
        {
            tabla.ColumnsDefinition(d =>
            {
                foreach (var w in t.Anchos)
                    d.RelativeColumn(w);
            });
            tabla.Header(h =>
            {
                for (var i = 0; i < t.Encabezados.Count; i++)
                {
                    var celda = h.Cell().Background(FondoEncabezado).PaddingVertical(4).PaddingHorizontal(5);
                    (i >= t.PrimeraNumerica ? celda.AlignRight() : celda).Text(t.Encabezados[i]).FontSize(8).Bold();
                }
            });
            foreach (var fila in t.Filas)
            {
                for (var i = 0; i < fila.Count; i++)
                {
                    var celda = tabla.Cell().BorderBottom(0.5f).BorderColor(Hairline).PaddingVertical(3).PaddingHorizontal(5);
                    (i >= t.PrimeraNumerica ? celda.AlignRight() : celda).Text(fila[i]).FontSize(8.5f);
                }
            }
        });
}
