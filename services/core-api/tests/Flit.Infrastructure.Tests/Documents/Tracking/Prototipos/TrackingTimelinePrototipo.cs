using System.Globalization;
using Flit.Infrastructure.Documents;
using Flit.Infrastructure.Documents.Branding;
using Flit.Infrastructure.Documents.Reports;
using Flit.Infrastructure.Documents.Tracking;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking;
using QuestPDF;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Flit.Infrastructure.Tests.Documents.Tracking.Prototipos;

public enum VarianteTracking
{
    /// <summary>Fiel a la pantalla: riel + tarjetas completas con cuadrícula de 2 columnas.</summary>
    A,

    /// <summary>Compacta: mismo estilo, tarjeta de 2-3 líneas.</summary>
    B,

    /// <summary>Híbrida: A como cuerpo + anexo con la tabla de los 11 campos (apaisado).</summary>
    C,
}

/// <summary>
/// PROTOTIPO (Épica #14781, rediseño del contenido): línea de tiempo vertical (riel + tarjetas) como la de la pantalla.
/// Vive en las pruebas para que nunca viaje al producto; no está cableado a endpoints ni a DI. Todo texto de datos pasa por
/// <see cref="TrackingPdfSaneo.Limpio"/> igual que el generador de hoy (descripción y motivo); nombres y compañías no se tocan.
/// El SVG dinámico lleva solo números y colores, nunca texto.
/// </summary>
public static class TrackingTimelinePrototipo
{
    // Tokens de la pantalla (px → pt ×0.75).
    private const string Riel = "#a9c9fc";
    private const string Azul = "#1d53ff";
    private const string AzulHalo = "#557eff";
    private const string Turquesa = "#00dbd5";
    private const string Tinta = FlitDocumentTheme.DarkNavy;
    private const string EtiquetaTenue = "#737D8F"; // #162744 al 60 % sobre blanco
    private const string VerdeTexto = "#4f7121";
    private const string VerdeBorde = "#8cc63f";
    private const string VerdeFondo = "#f4f9ec";
    private const string FondoDocumento = "#e6f0ff";
    private const string Hairline = "#DFE5ED";
    private const string Track = "#EEF1F6";
    private const string Muted = "#59677D";

    private static readonly float[] AnchosAnexo = [1.1f, 0.8f, 1.3f, 1.2f, 1.3f, 2.0f, 1.1f, 1.2f, 1.2f, 1.4f, 1.2f];

    // EnsureSpace(min(estimado, tope)): una tarjeta enorme empieza donde está y se parte, sin dejar media página en blanco.
    private const float TopeEnsureA = 230f;
    private const float TopeEnsureB = 120f;

    private const float EtiquetaEnLinea = 84f; // 112 px

    private const float AnchoRiel = 24f;     // columna del riel
    private const float CentroRiel = 8f;     // x del riel y del punto
    private const float PuntoY = 9f;         // centro del punto desde el borde superior de la tarjeta
    private const float RadioPunto = 4.5f;   // 12 px de diámetro
    private const float RadioHalo = 7.5f;    // +4 px de halo
    private const float RadioTarjeta = 6.75f; // 9 px
    private const float SeparacionA = 12f;   // 16 px
    private const float SeparacionB = 8f;
    private const float Texto = 9f;          // 12 px

    static TrackingTimelinePrototipo()
    {
        Settings.License = LicenseType.Community;
    }

    /// <summary>Tarjeta ya con el texto saneado (lo que se imprime).</summary>
    public sealed record Tarjeta(
        string Titulo, string Detalle, string? Quien, string? Compania, string Fecha, string? Motivo,
        string? Responsable, bool EsDocumento, string? Archivo, bool Vigente);

    public static byte[] Generate(TrackingPdfContent content, VarianteTracking variante)
    {
        ArgumentNullException.ThrowIfNull(content);
        var tarjetas = Tarjetas(content);
        var cabecera = TrackingPdfGenerator.Cabecera(content, DateTimeOffset.UtcNow);

        return Document.Create(doc =>
        {
            doc.Page(page =>
            {
                TabularReportPdfGenerator.ConfigurePage(page, landscape: false, header =>
                {
                    header.Item().Text(t => t.Span("Trámites").FontSize(9).FontColor(Color.FromHex(Muted)));
                    header.Item().Text(t => t.Span(cabecera[0]).Bold().FontSize(15));
                    header.Item().Text(t => t.Span(cabecera[1]).FontSize(9).FontColor(Color.FromHex(Muted)));
                }, footer => footer.Span($"Radicado {content.Header.Radicado}"));

                page.Content().PaddingHorizontal(FlitDocumentTheme.MarginCm, Unit.Centimetre).PaddingVertical(8).Column(col =>
                {
                    col.Spacing(12);
                    col.Item().Element(c => Ficha(c, content.Header));
                    if (tarjetas.Count == 0)
                    {
                        col.Item().Element(VaciaTarjeta);
                        return;
                    }

                    col.Item().Column(linea =>
                    {
                        for (var i = 0; i < tarjetas.Count; i++)
                        {
                            var (t, primera, ultima) = (tarjetas[i], i == 0, i == tarjetas.Count - 1);
                            linea.Item().Element(c =>
                            {
                                if (variante == VarianteTracking.B)
                                    FilaCompacta(c, t, primera, ultima);
                                else
                                    FilaCompleta(c, t, primera, ultima);
                            });
                        }
                    });
                });
            });

            if (variante == VarianteTracking.C)
                doc.Page(page => Anexo(page, content));
        }).GeneratePdf();
    }

    // ── Datos ──────────────────────────────────────────────────────────────

    /// <summary>Texto de cada tarjeta, en el orden recibido (ascendente), con el saneo ya aplicado.</summary>
    public static IReadOnlyList<Tarjeta> Tarjetas(TrackingPdfContent content)
    {
        var lista = new List<Tarjeta>(content.Rows.Count);
        for (var i = 0; i < content.Rows.Count; i++)
        {
            var r = content.Rows[i];
            var detalleCrudo = r.Detalle ?? "";
            string titulo, detalle;
            string? archivo = null;
            var corte = detalleCrudo.IndexOf(": ", StringComparison.Ordinal);
            switch (r.Tipo)
            {
                case "estado":
                {
                    // En pantalla el título es el ESTADO NUEVO y el detalle «X desde Y» (si no hay anterior, solo el estado).
                    var flecha = detalleCrudo.IndexOf(" → ", StringComparison.Ordinal);
                    titulo = flecha > 0 ? detalleCrudo[(flecha + 3)..] : detalleCrudo;
                    detalle = flecha > 0 ? $"{titulo} desde {detalleCrudo[..flecha]}" : titulo;
                    break;
                }
                case "documento":
                    titulo = corte > 0 ? detalleCrudo[..corte] : "Documento";
                    detalle = corte > 0 ? detalleCrudo[(corte + 2)..] : detalleCrudo;
                    archivo = detalle;
                    break;
                default:
                    titulo = corte > 0 ? detalleCrudo[..corte] : detalleCrudo;
                    detalle = corte > 0 ? detalleCrudo[(corte + 2)..] : "";
                    break;
            }

            var responsable = !string.IsNullOrWhiteSpace(r.Responsable) && r.Responsable != content.Header.Responsable
                ? r.Responsable
                : null;
            lista.Add(new Tarjeta(
                TrackingPdfSaneo.Limpio(titulo) ?? "",
                TrackingPdfSaneo.Limpio(detalle) ?? "",
                Presente(r.Quien),
                Presente(r.CompaniaActor),
                FlitDocumentDate.Format(r.Fecha),
                string.IsNullOrWhiteSpace(r.Motivo) ? null : TrackingPdfSaneo.Limpio(r.Motivo),
                responsable,
                r.Tipo == "documento",
                archivo is null ? null : TrackingPdfSaneo.Limpio(archivo),
                i == content.Rows.Count - 1));
        }

        return lista;
    }

    /// <summary>Un campo sin dato (vacío o «—») no se pinta en las tarjetas; el anexo sí conserva los «—».</summary>
    private static string? Presente(string? v) =>
        string.IsNullOrWhiteSpace(v) || v == TrackingPdfGenerator.Vacio ? null : v;

    // ── Ficha ──────────────────────────────────────────────────────────────

    private static void Ficha(IContainer c, TrackingPdfHeader h) =>
        c.Layers(l =>
        {
            l.Layer().Svg(s => RectSvg(s.Width, s.Height, "#f4f8ff", Riel, RadioTarjeta));
            l.PrimaryLayer().Padding(10).Table(t =>
            {
                t.ColumnsDefinition(c =>
                {
                    c.RelativeColumn();
                    c.RelativeColumn();
                    c.RelativeColumn();
                });
                void Celda(string etiqueta, string? valor, uint columnas = 1) =>
                    t.Cell().ColumnSpan(columnas).PaddingRight(12).PaddingBottom(6).Element(x => Campo(x, etiqueta, valor));
                Celda("Radicado", h.Radicado);
                Celda("Placa", h.Placa);
                Celda("Responsable", h.Responsable);
                Celda("Cliente / compañía", h.Cliente, 2);
                Celda("OT", h.Ot);
                if (!string.IsNullOrWhiteSpace(h.Identificacion))
                    Celda("Identificación", h.Identificacion, 3);
            });
        });

    private static void Campo(IContainer c, string etiqueta, string? valor) =>
        c.Column(col =>
        {
            col.Item().Text(etiqueta).FontSize(Texto).FontFamily(FlitDocumentTheme.FontMedium).FontColor(Color.FromHex(EtiquetaTenue));
            col.Item().Text(string.IsNullOrWhiteSpace(valor) ? TrackingPdfGenerator.Vacio : valor)
                .FontSize(Texto).FontFamily(FlitDocumentTheme.FontMedium).FontColor(Color.FromHex(Tinta));
        });

    /// <summary>Dato en línea como en pantalla: etiqueta a la izquierda (columna fija ~112 px, 60 % de opacidad) y valor a la derecha.</summary>
    private static void CampoEnLinea(IContainer c, string etiqueta, string valor) =>
        c.Row(r =>
        {
            r.ConstantItem(EtiquetaEnLinea).Text(etiqueta).FontSize(Texto).FontFamily(FlitDocumentTheme.FontMedium).FontColor(Color.FromHex(EtiquetaTenue));
            r.RelativeItem().Text(valor).FontSize(Texto).FontFamily(FlitDocumentTheme.FontMedium).FontColor(Color.FromHex(Tinta));
        });

    // ── Variante A / C: tarjeta completa ───────────────────────────────────

    private static void FilaCompleta(IContainer c, Tarjeta t, bool primera, bool ultima)
    {
        var estimado = Math.Min(EstimarAlto(t), TopeEnsureA);
        c.EnsureSpace(estimado).Layers(l =>
        {
            l.Layer().Svg(s => FilaSvg(s.Width, s.Height, primera, ultima, t.Vigente, SeparacionA));
            l.PrimaryLayer().PaddingLeft(AnchoRiel).PaddingTop(primera ? 0 : SeparacionA).Padding(10).Column(col =>
            {
                col.Spacing(4);
                col.Item().Row(r =>
                {
                    r.RelativeItem().AlignMiddle().Text(t.Titulo).FontSize(Texto).Bold().FontColor(Color.FromHex(Azul));
                    if (t.Vigente)
                        r.AutoItem().Element(Vigente);
                });
                if (t.Quien is not null || t.Compania is not null)
                    col.Item().Row(r =>
                    {
                        r.Spacing(18);
                        r.RelativeItem().Element(x =>
                        {
                            if (t.Quien is not null)
                                CampoEnLinea(x, "Gestor", t.Quien);
                        });
                        r.RelativeItem().Element(x =>
                        {
                            if (t.Compania is not null)
                                CampoEnLinea(x, "Empresa", t.Compania);
                        });
                    });
                col.Item().Row(r =>
                {
                    r.Spacing(18);
                    r.RelativeItem().Element(x => CampoEnLinea(x, "Fecha y hora", t.Fecha));
                    r.RelativeItem().Element(x =>
                    {
                        if (t.Responsable is not null)
                            CampoEnLinea(x, "Responsable", t.Responsable);
                    });
                });
                if (t.EsDocumento)
                    col.Item().Element(x => BloqueDocumento(x, t.Archivo));
                else if (!string.IsNullOrWhiteSpace(t.Detalle))
                    col.Item().Element(x => CampoEnLinea(x, "Detalle", t.Detalle));
                if (t.Motivo is not null)
                    col.Item().Element(x => CampoEnLinea(x, "Observación", t.Motivo));
            });
        });
    }

    private static void BloqueDocumento(IContainer c, string? archivo) =>
        c.Layers(l =>
        {
            l.Layer().Svg(s => RectSvg(s.Width, s.Height, FondoDocumento, Riel, RadioTarjeta));
            l.PrimaryLayer().Padding(8).Column(col =>
            {
                col.Item().Text("Documento").FontSize(Texto).FontFamily(FlitDocumentTheme.FontMedium).FontColor(Color.FromHex(Azul));
                col.Item().Text(string.IsNullOrWhiteSpace(archivo) ? TrackingPdfGenerator.Vacio : archivo)
                    .FontSize(Texto).FontFamily(FlitDocumentTheme.FontMedium).FontColor(Color.FromHex(Azul));
            });
        });

    private static void Vigente(IContainer c) =>
        c.Layers(l =>
        {
            l.Layer().Svg(s => PildoraSvg(s.Width, s.Height));
            l.PrimaryLayer().PaddingVertical(2).PaddingLeft(16).PaddingRight(12).Text("Vigente")
                .FontSize(8).FontFamily(FlitDocumentTheme.FontMedium).FontColor(Color.FromHex(VerdeTexto));
        });

    // ── Variante B: tarjeta compacta ───────────────────────────────────────

    private static void FilaCompacta(IContainer c, Tarjeta t, bool primera, bool ultima)
    {
        var estimado = Math.Min(EstimarAltoCompacto(t), TopeEnsureB);
        c.EnsureSpace(estimado).Layers(l =>
        {
            l.Layer().Svg(s => FilaSvg(s.Width, s.Height, primera, ultima, t.Vigente, SeparacionB));
            l.PrimaryLayer().PaddingLeft(AnchoRiel).PaddingTop(primera ? 0 : SeparacionB).PaddingHorizontal(8).PaddingVertical(6).Column(col =>
            {
                col.Spacing(2);
                col.Item().Row(r =>
                {
                    r.RelativeItem().AlignMiddle().Text(t.Titulo).FontSize(8.5f).Bold().FontColor(Color.FromHex(Azul));
                    if (t.Vigente)
                        r.AutoItem().PaddingRight(6).Element(Vigente);
                    r.AutoItem().AlignMiddle().Text(t.Fecha).FontSize(8).FontColor(Color.FromHex(Muted));
                });
                var partes = new List<string>();
                if (t.Quien is not null)
                    partes.Add(t.Quien);
                if (t.Compania is not null)
                    partes.Add(t.Compania);
                if (t.Responsable is not null)
                    partes.Add($"Resp.: {t.Responsable}");
                if (partes.Count > 0)
                    col.Item().Text(string.Join(" · ", partes)).FontSize(8).FontColor(Color.FromHex(EtiquetaTenue));
                if (!string.IsNullOrWhiteSpace(t.Detalle))
                    col.Item().Text(t.Detalle).FontSize(8.5f).FontFamily(FlitDocumentTheme.FontMedium).FontColor(Color.FromHex(t.EsDocumento ? Azul : Tinta));
                if (t.Motivo is not null)
                    col.Item().Text($"Motivo: {t.Motivo}").FontSize(8).FontColor(Color.FromHex(Tinta));
            });
        });
    }

    private static void VaciaTarjeta(IContainer c) =>
        c.Layers(l =>
        {
            l.Layer().Svg(s => FilaSvg(s.Width, s.Height, primera: true, ultima: true, vigente: true, 0));
            l.PrimaryLayer().PaddingLeft(AnchoRiel).Padding(10).Column(col =>
            {
                col.Item().Text("Sin movimientos").FontSize(Texto).Bold().FontColor(Color.FromHex(Azul));
                col.Item().Text("Este trámite todavía no registra movimientos.").FontSize(Texto).FontColor(Color.FromHex(EtiquetaTenue));
            });
        });

    // ── Anexo (C) ──────────────────────────────────────────────────────────

    private static void Anexo(PageDescriptor page, TrackingPdfContent content)
    {
        var filas = TrackingPdfGenerator.Tabla(content);
        TabularReportPdfGenerator.ConfigurePage(page, landscape: true, header =>
        {
            header.Item().Text(t => t.Span("Trámites").FontSize(9).FontColor(Color.FromHex(Muted)));
            header.Item().Text(t => t.Span("Anexo: detalle de movimientos").Bold().FontSize(15));
            header.Item().Text(t => t.Span($"Radicado {content.Header.Radicado}").FontSize(9).FontColor(Color.FromHex(Muted)));
        }, footer => footer.Span($"Radicado {content.Header.Radicado}"));

        page.Content().PaddingHorizontal(FlitDocumentTheme.MarginCm, Unit.Centimetre).PaddingVertical(8).Table(t =>
        {
            t.ColumnsDefinition(c =>
            {
                foreach (var w in AnchosAnexo)
                    c.RelativeColumn(w);
            });
            t.Header(hd =>
            {
                foreach (var label in TrackingPdfGenerator.Headers)
                    hd.Cell().Background(Color.FromHex(Track)).Border(0.5f).BorderColor(Color.FromHex(Hairline))
                        .Padding(2).Text(x => x.Span(label).FontSize(6.5f).Bold());
            });
            foreach (var fila in filas)
                FilaDeTabla(t, fila);
        });
    }

    /// <summary>
    /// Una fila de la tabla que NO se parte entre páginas (ShowEntire por celda). Si alguna celda es tan larga que no cabría ni
    /// en una página (motivo de decenas de líneas), la fila se deja partir: ShowEntire en un elemento más alto que la página
    /// lanza DocumentLayoutException.
    /// </summary>
    private static void FilaDeTabla(TableDescriptor t, IReadOnlyList<string> fila)
    {
        var entera = fila.All(celda => celda.Length <= MaxCaracteresCeldaEntera);
        foreach (var celda in fila)
        {
            IContainer c = t.Cell().Border(0.5f).BorderColor(Color.FromHex(Hairline)).Padding(2);
            if (entera)
                c = c.ShowEntire();
            c.Text(celda).FontSize(6.5f).FontColor(Color.FromHex(Tinta));
        }
    }

    private const int MaxCaracteresCeldaEntera = 600;

    /// <summary>
    /// «Hoy» con la corrección del anexo (filas que no se parten entre páginas) para comparar en justicia. Es la misma tabla del
    /// generador de producción; NO lo reemplaza ni lo modifica.
    /// </summary>
    public static byte[] GenerateHoyConFilasEnteras(TrackingPdfContent content)
    {
        var cabecera = TrackingPdfGenerator.Cabecera(content, DateTimeOffset.UtcNow);
        return Document.Create(doc => doc.Page(page =>
        {
            TabularReportPdfGenerator.ConfigurePage(page, landscape: true, header =>
            {
                header.Item().Text(t => t.Span("Trámites").FontSize(9).FontColor(Color.FromHex(Muted)));
                header.Item().Text(t => t.Span(cabecera[0]).Bold().FontSize(15));
                header.Item().Text(t => t.Span(cabecera[1]).FontSize(9).FontColor(Color.FromHex(Muted)));
            }, footer => footer.Span($"Radicado {content.Header.Radicado}"));
            page.Content().PaddingHorizontal(FlitDocumentTheme.MarginCm, Unit.Centimetre).PaddingVertical(8).Table(t =>
            {
                t.ColumnsDefinition(c =>
                {
                    foreach (var w in AnchosAnexo)
                        c.RelativeColumn(w);
                });
                t.Header(hd =>
                {
                    foreach (var label in TrackingPdfGenerator.Headers)
                        hd.Cell().Background(Color.FromHex(Track)).Border(0.5f).BorderColor(Color.FromHex(Hairline))
                            .Padding(2).Text(x => x.Span(label).FontSize(6.5f).Bold());
                });
                foreach (var fila in TrackingPdfGenerator.Tabla(content))
                    FilaDeTabla(t, fila);
            });
        })).GeneratePdf();
    }

    // ── Estimación de alto (para EnsureSpace) ──────────────────────────────

    private static float AnchoTexto => (float)(FlitDocumentTheme.Page.Width - (2 * FlitDocumentTheme.MarginCm * FlitDocumentTheme.CmToPt)) - AnchoRiel - 20f;

    private static int Lineas(string? texto, float tamano, float ancho)
    {
        if (string.IsNullOrEmpty(texto))
            return 0;
        var porLinea = Math.Max(8, (int)(ancho / (tamano * 0.55f)));
        return (int)Math.Ceiling(texto.Length / (double)porLinea);
    }

    private static float AnchoValorEnLinea => AnchoTexto - EtiquetaEnLinea;

    /// <summary>Alto aproximado de una tarjeta A (datos en línea); sirve solo para EnsureSpace, así que prefiere pasarse poco.</summary>
    private static float EstimarAlto(Tarjeta t)
    {
        const float linea = 12.5f;
        var filas = 14f; // título
        var mitad = (AnchoValorEnLinea - 18f) / 2f - 10f;
        if (t.Quien is not null || t.Compania is not null)
            filas += Math.Max(Lineas(t.Quien, Texto, mitad - 70f), Lineas(t.Compania, Texto, mitad - 70f)) * linea;
        filas += linea; // fecha (+ responsable)
        filas += t.EsDocumento ? 40f : Lineas(t.Detalle, Texto, AnchoValorEnLinea) * linea;
        filas += t.Motivo is null ? 0 : Lineas(t.Motivo, Texto, AnchoValorEnLinea) * linea;
        return 20f + filas + (4f * 4) + SeparacionA;
    }

    private static float EstimarAltoCompacto(Tarjeta t) =>
        12f + 12f + 11f + SeparacionB + (Lineas(t.Detalle, 8.5f, AnchoTexto) * 11f)
        + (t.Motivo is null ? 0 : Lineas("Motivo: " + t.Motivo, 8f, AnchoTexto) * 10.5f);

    // ── SVG dinámico: solo números y colores ───────────────────────────────

    private static string N(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Envolver(float w, float h, string cuerpo) =>
        $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{N(w)}\" height=\"{N(h)}\" viewBox=\"0 0 {N(w)} {N(h)}\">{cuerpo}</svg>";

    internal static string RectSvg(float w, float h, string relleno, string borde, float radio)
    {
        var r = Math.Min(radio, Math.Min(w, h) / 2);
        return Envolver(w, h,
            $"<rect x=\"0.4\" y=\"0.4\" width=\"{N(Math.Max(0, w - 0.8f))}\" height=\"{N(Math.Max(0, h - 0.8f))}\" rx=\"{N(r)}\" fill=\"{relleno}\" stroke=\"{borde}\" stroke-width=\"0.75\"/>");
    }

    /// <summary>
    /// Fila completa: riel vertical (sin sobresalir arriba del primer punto ni debajo del último), punto con halo y el
    /// recuadro redondeado de la tarjeta (alto de la fila menos la separación inferior).
    /// </summary>
    internal static string FilaSvg(float w, float h, bool primera, bool ultima, bool vigente, float separacion)
    {
        // La separación va ARRIBA de cada tarjeta (salvo la primera): el riel la cruza para unir con la tarjeta anterior y no
        // queda un tramo suelto al pie de la página.
        var top = primera ? 0 : separacion;
        var alto = Math.Max(0, h - top);
        var puntoY = top + Math.Min(PuntoY, Math.Max(RadioPunto, alto / 2));
        var y0 = primera ? puntoY : 0;
        var y1 = ultima ? puntoY : h;
        var color = vigente ? Turquesa : Azul;
        var halo = vigente ? Turquesa : AzulHalo;
        var opacidad = vigente ? "0.25" : "0.10";
        var cuerpo = $"<line x1=\"{N(CentroRiel)}\" y1=\"{N(y0)}\" x2=\"{N(CentroRiel)}\" y2=\"{N(y1)}\" stroke=\"{Riel}\" stroke-width=\"0.75\"/>"
            + $"<rect x=\"{N(AnchoRiel)}\" y=\"{N(top + 0.4f)}\" width=\"{N(Math.Max(0, w - AnchoRiel - 0.4f))}\" height=\"{N(Math.Max(0, alto - 0.8f))}\" rx=\"{N(RadioTarjeta)}\" fill=\"#FFFFFF\" stroke=\"{Riel}\" stroke-width=\"0.75\"/>"
            + $"<circle cx=\"{N(CentroRiel)}\" cy=\"{N(puntoY)}\" r=\"{N(RadioHalo)}\" fill=\"{halo}\" fill-opacity=\"{opacidad}\"/>"
            + $"<circle cx=\"{N(CentroRiel)}\" cy=\"{N(puntoY)}\" r=\"{N(RadioPunto)}\" fill=\"{color}\"/>";
        return Envolver(w, h, cuerpo);
    }

    /// <summary>Píldora «Vigente»: borde y relleno verdes, punto a la izquierda y punta de flecha a la derecha.</summary>
    internal static string PildoraSvg(float w, float h)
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
