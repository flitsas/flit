using Flit.Comparendos.Api.Infraestructura.Pdf;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Flit.Comparendos.Api.Infraestructura.Pdf.Seguimiento;

/// <summary>Puerto del PDF de seguimiento. Falla con excepción: nunca devuelve un archivo parcial.</summary>
public interface ISeguimientoPdfGenerador
{
    byte[] Generar(SeguimientoContenido contenido, DateTimeOffset generado);
}

/// <summary>
/// PDF de seguimiento del comparendo con el estilo de la familia del PDF de Trámites (propuesta A): Carta vertical con el
/// membrete FLIT, ficha arriba y, como secciones de un mismo documento, la línea de tiempo (riel + tarjetas con el punto del color
/// del actor, del más antiguo al más reciente), los cambios de datos, el historial de conductores y las solicitudes de cambio de
/// contraventor. Una sección sin datos dice «Sin registros». Adaptado de <c>TrackingPdfGenerator</c> de core-api: este servicio
/// no referencia core-api.
/// </summary>
public sealed class SeguimientoPdfGenerador : ISeguimientoPdfGenerador
{
    private const string Tinta = "#162744";
    private const string Muted = "#59677D";
    private const string EtiquetaTenue = "#737D8F";
    private const string FondoFicha = "#f4f8ff";
    private const string Fondo = "#EEF1F6";
    private const string Hairline = "#DFE5ED";
    private const string Medio = "Poppins Medium";

    public const string SinRegistros = "Sin registros";

    private const float Texto = 9f;
    private const float Separacion = 12f;
    private const float EtiquetaEnLinea = 84f;
    private const float TopeEnsureSpace = 230f;
    private const int MaxCaracteresCeldaEntera = 600;
    private static readonly string[] EncabezadosCambios = ["Fecha", "Fuente", "Campo", "Antes → ahora"];
    private static readonly float[] AnchosCambios = [1.15f, 1.05f, 1.2f, 3f];

    public byte[] Generar(SeguimientoContenido contenido, DateTimeOffset generado)
    {
        ArgumentNullException.ThrowIfNull(contenido);
        var c = contenido;
        HtmlAPdf.Inicializar();
        var membrete = MembretePdf.Flit;
        var margen = HtmlAPdf.MargenMembreteCm;

        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.Letter);
            page.Margin(0);
            page.DefaultTextStyle(t => t.FontFamily("Poppins").FontSize(Texto).FontColor(Tinta));
            page.Header().Column(h =>
            {
                h.Item().Height(margen, Unit.Centimetre).AlignTop().Svg(membrete.BandaSuperiorSvg!);
                h.Item().PaddingHorizontal(margen, Unit.Centimetre).Column(b =>
                {
                    b.Item().Text(t => t.Span("Gestión de comparendos").FontSize(9).FontColor(Muted));
                    b.Item().Text(t => t.Span("Seguimiento del comparendo").Bold().FontSize(15));
                    b.Item().Text(t => t.Span($"Comparendo {c.Numero}  ·  Generado: {FechaColombia.FechaHora(generado)}").FontSize(9).FontColor(Muted));
                    b.Item().PaddingTop(4).LineHorizontal(0.75f).LineColor(Hairline);
                });
            });
            page.Footer().Column(pie =>
            {
                pie.Item().PaddingHorizontal(margen, Unit.Centimetre).PaddingBottom(4).Row(r =>
                {
                    r.RelativeItem().Text($"Generado por FLIT · Comparendo {c.Numero}").FontSize(7).FontColor(Muted);
                    r.AutoItem().Text(t =>
                    {
                        t.DefaultTextStyle(s => s.FontSize(7).FontColor(Muted));
                        t.CurrentPageNumber();
                        t.Span(" / ");
                        t.TotalPages();
                    });
                });
                pie.Item().Height(margen, Unit.Centimetre).AlignBottom().Svg(membrete.BandaInferiorSvg!);
            });
            page.Content().PaddingHorizontal(margen, Unit.Centimetre).PaddingVertical(8).Column(col =>
            {
                col.Spacing(14);
                col.Item().Element(x => PintarFicha(x, c.Ficha));

                Seccion(col, "Línea de tiempo", c.Eventos.Count == 0, () =>
                {
                    col.Item().Column(linea =>
                    {
                        for (var i = 0; i < c.Eventos.Count; i++)
                        {
                            var (e, primera, ultima) = (c.Eventos[i], i == 0, i == c.Eventos.Count - 1);
                            linea.Item().Element(x => PintarEvento(x, e, primera, ultima));
                        }
                    });
                });

                Seccion(col, "Cambios de datos", c.Cambios.Count == 0, () => col.Item().Element(x => PintarCambios(x, c.Cambios)));

                Seccion(col, "Conductor", c.Conductores.Count == 0, () =>
                {
                    col.Item().Column(l =>
                    {
                        l.Spacing(8);
                        foreach (var h in c.Conductores)
                            l.Item().Element(x => PintarConductor(x, h));
                    });
                });

                Seccion(col, "Solicitudes de cambio de contraventor", c.Intentos.Count == 0, () =>
                {
                    col.Item().Column(l =>
                    {
                        l.Spacing(8);
                        foreach (var i in c.Intentos)
                            l.Item().Element(x => PintarIntento(x, i));
                    });
                });
            });
        })).WithMetadata(new DocumentMetadata { Title = $"Seguimiento del comparendo {c.Numero}", Author = "FLIT · Gestión de Comparendos" }).GeneratePdf();
    }

    private static void Seccion(ColumnDescriptor col, string titulo, bool vacia, Action contenido)
    {
        // El título no se queda solo al pie de una página: pide espacio para el título y un poco del contenido.
        col.Item().EnsureSpace(110).Text(titulo).FontSize(11).Bold().FontColor(Tinta);
        if (vacia)
            col.Item().Text(SinRegistros).FontColor(EtiquetaTenue);
        else
            contenido();
    }

    // ── Ficha ──────────────────────────────────────────────────────────────

    private static void PintarFicha(IContainer c, IReadOnlyList<(string Etiqueta, string Valor)> ficha) =>
        c.Layers(l =>
        {
            l.Layer().Svg(s => SeguimientoPdfSvg.Recuadro(s.Width, s.Height, FondoFicha, SeguimientoPdfSvg.Riel, SeguimientoPdfSvg.RadioTarjeta));
            l.PrimaryLayer().Padding(10).Table(t =>
            {
                t.ColumnsDefinition(cols =>
                {
                    cols.RelativeColumn();
                    cols.RelativeColumn();
                    cols.RelativeColumn();
                });
                foreach (var (etiqueta, valor) in ficha)
                    t.Cell().ColumnSpan(etiqueta == "Organismo de tránsito" ? 2u : 1u).PaddingRight(12).PaddingBottom(6).Column(x =>
                    {
                        x.Item().Text(etiqueta).FontSize(Texto).FontFamily(Medio).FontColor(EtiquetaTenue);
                        x.Item().Text(valor).FontSize(Texto).FontFamily(Medio).FontColor(Tinta);
                    });
            });
        });

    private static void CampoEnLinea(IContainer c, string etiqueta, string valor) =>
        c.Row(r =>
        {
            r.ConstantItem(EtiquetaEnLinea).Text(etiqueta).FontSize(Texto).FontFamily(Medio).FontColor(EtiquetaTenue);
            r.RelativeItem().Text(valor).FontSize(Texto).FontFamily(Medio).FontColor(Tinta);
        });

    // ── Línea de tiempo ────────────────────────────────────────────────────

    private static void PintarEvento(IContainer c, TarjetaEvento e, bool primera, bool ultima) =>
        c.EnsureSpace(Math.Min(EstimarAlto(e), TopeEnsureSpace)).Layers(l =>
        {
            var color = EtiquetasSeguimiento.ColorDeActor(e.Actor);
            l.Layer().Svg(s => SeguimientoPdfSvg.Fila(s.Width, s.Height, primera, ultima, color, Separacion));
            l.PrimaryLayer().PaddingLeft(SeguimientoPdfSvg.AnchoRiel).PaddingTop(primera ? 0 : Separacion).Padding(10).Column(col =>
            {
                col.Spacing(4);
                col.Item().Text(e.Titulo).FontSize(Texto).Bold().FontColor(SeguimientoPdfSvg.Azul);
                col.Item().Element(x => CampoEnLinea(x, "Fecha y hora", e.Narracion is null ? e.Fecha : $"{e.Fecha} · {e.Narracion}"));
                col.Item().Element(x => CampoEnLinea(x, "Quién", e.Quien));
                if (e.Detalle is not null)
                    col.Item().Element(x => CampoEnLinea(x, "Detalle", e.Detalle));
            });
        });

    // ── Cambios de datos (compacto) ────────────────────────────────────────

    private static void PintarCambios(IContainer c, IReadOnlyList<FilaCambio> cambios) =>
        c.Table(t =>
        {
            t.ColumnsDefinition(cols =>
            {
                foreach (var w in AnchosCambios)
                    cols.RelativeColumn(w);
            });
            t.Header(h =>
            {
                foreach (var etiqueta in EncabezadosCambios)
                    h.Cell().Background(Fondo).Border(0.5f).BorderColor(Hairline).Padding(3).Text(etiqueta).FontSize(8).Bold();
            });
            foreach (var f in cambios)
            {
                var cambio = $"{f.Antes} → {f.Ahora}" + (f.NoEsFuentePrincipal ? " (no es la fuente principal)" : "");
                string[] celdas = [f.Fecha, f.Fuente, f.Campo, cambio];
                var entera = celdas.All(x => x.Length <= MaxCaracteresCeldaEntera);
                foreach (var texto in celdas)
                {
                    IContainer celda = t.Cell().Border(0.5f).BorderColor(Hairline).Padding(3);
                    if (entera)
                        celda = celda.ShowEntire();
                    celda.Text(texto).FontSize(8);
                }
            }
        });

    // ── Conductor y solicitudes (tarjetas sin riel) ────────────────────────

    private static void PintarConductor(IContainer c, TarjetaConductor h) =>
        c.EnsureSpace(110).Layers(l =>
        {
            l.Layer().Svg(s => SeguimientoPdfSvg.Recuadro(s.Width, s.Height, "#FFFFFF", SeguimientoPdfSvg.Riel, SeguimientoPdfSvg.RadioTarjeta));
            l.PrimaryLayer().Padding(10).Column(col =>
            {
                col.Spacing(4);
                col.Item().Text(h.Origen).FontSize(Texto).Bold().FontColor(SeguimientoPdfSvg.Azul);
                col.Item().Element(x => CampoEnLinea(x, "Fecha y hora", h.Fecha));
                if (h.Quien is not null)
                    col.Item().Element(x => CampoEnLinea(x, "Quién", h.Quien));
                col.Item().Element(x => CampoEnLinea(x, "Cambio", h.Cambio));
                if (h.Motivo is not null)
                    col.Item().Element(x => CampoEnLinea(x, "Motivo", h.Motivo));
            });
        });

    private static void PintarIntento(IContainer c, TarjetaIntento i) =>
        c.EnsureSpace(100).Layers(l =>
        {
            l.Layer().Svg(s => SeguimientoPdfSvg.Recuadro(s.Width, s.Height, "#FFFFFF", SeguimientoPdfSvg.Riel, SeguimientoPdfSvg.RadioTarjeta));
            l.PrimaryLayer().Padding(10).Column(col =>
            {
                col.Spacing(4);
                col.Item().Text($"{i.Titulo} · {i.Estado}").FontSize(Texto).Bold().FontColor(SeguimientoPdfSvg.Azul);
                col.Item().Element(x => CampoEnLinea(x, "Solicitado", i.Solicitado));
                if (i.RespuestaDelOt is not null)
                    col.Item().Element(x => CampoEnLinea(x, "Respuesta del OT", i.RespuestaDelOt));
                if (i.Causal is not null)
                    col.Item().Element(x => CampoEnLinea(x, "Causal", i.Causal));
            });
        });

    // ── Estimación de alto (solo para EnsureSpace; prefiere pasarse poco) ──

    internal static float EstimarAlto(TarjetaEvento e)
    {
        const float linea = 12.5f;
        var ancho = (float)(PageSizes.Letter.Width - (2 * HtmlAPdf.MargenMembreteCm * 72d / 2.54d)) - SeguimientoPdfSvg.AnchoRiel - 20f - EtiquetaEnLinea;
        var filas = 14f + linea + linea;
        var lineasDetalle = e.Detalle is null ? 0 : (int)Math.Ceiling(e.Detalle.Length / (double)Math.Max(8, (int)(ancho / (Texto * 0.55f))));
        var lineasFecha = e.Narracion is null ? 0 : (int)Math.Ceiling(((e.Fecha.Length + e.Narracion.Length + 3) * Texto * 0.55f) / ancho) - 1;
        return 20f + filas + (lineasDetalle * linea) + (Math.Max(0, lineasFecha) * linea) + 12f + Separacion;
    }
}
