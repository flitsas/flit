using Flit.Infrastructure.Documents.Branding;
using Flit.Infrastructure.Documents.Reports;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking;
using QuestPDF;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Flit.Infrastructure.Documents.Tracking;

/// <summary>Épica #14781 — puerto del PDF de tracking (trámite e identidad). Falla con excepción: nunca devuelve un archivo parcial.</summary>
public interface ITrackingPdfGenerator
{
    byte[] Generate(TrackingPdfContent content);
}

/// <summary>
/// PDF individual del tracking con el estilo de la línea de tiempo de la pantalla: Carta vertical con el membrete FLIT, una
/// ficha con los datos fijos del trámite (radicado, placa, responsable, cliente, OT y, en identidad, la identificación) y un
/// riel vertical con una tarjeta por movimiento, en orden ascendente; el último es el «Vigente». Los campos sin dato no se
/// pintan, el responsable solo aparece en la tarjeta si difiere del de la ficha y el correo y el rol no se muestran.
/// Sin movimientos: una tarjeta «Sin movimientos»; no es un error. El texto libre pasa por <see cref="TrackingPdfSaneo"/>.
/// </summary>
/// <remarks>
/// Feature B (Oleada 1): <see cref="TrackingDocumentoPdfGenerator"/> reutiliza las piezas <c>internal</c> de esta clase (ficha,
/// dato en línea, píldora «Vigente», medidas). Cambiarlas cambia TAMBIÉN el PDF de Trámites/Identidad aprobado por el PO.
/// </remarks>
public sealed class TrackingPdfGenerator : ITrackingPdfGenerator
{
    // Tonos de los demás reportes en PDF (TabularReportPdfGenerator) y de la pantalla (tokens.css).
    internal const string Tinta = FlitDocumentTheme.DarkNavy;
    internal const string Muted = "#59677D";
    internal const string EtiquetaTenue = "#737D8F"; // #162744 al 60 % sobre blanco
    private const string VerdeTexto = "#4f7121";
    private const string FondoDocumento = "#e6f0ff";
    internal const string FondoFicha = "#f4f8ff";

    public const string SinMovimientos = "Sin movimientos";
    public const string Vacio = "—";

    internal const float Texto = 9f;               // 12 px
    internal const float Separacion = 12f;         // 16 px entre tarjetas
    internal const float EtiquetaEnLinea = 84f;    // 112 px
    internal const float TopeEnsureSpace = 230f;   // una tarjeta enorme empieza donde está y se parte

    static TrackingPdfGenerator()
    {
        Settings.License = LicenseType.Community;
    }

    /// <summary>Líneas de la cabecera repetida en cada página: título y «Radicado · Generado».</summary>
    internal static IReadOnlyList<string> Cabecera(TrackingPdfContent content, DateTimeOffset generado) =>
    [
        content.Titulo,
        $"{EtiquetaRadicado(content)}{content.Header.Radicado}  ·  Generado: {FlitDocumentDate.Format(generado)}",
    ];

    /// <summary>Sin trámite (validación de identidad sin radicado) no se dice «Radicado»: el texto ya es «Validación sin trámite».</summary>
    internal static bool SinTramite(TrackingPdfContent content) => content.NombreArchivoBase is not null;

    private static string EtiquetaRadicado(TrackingPdfContent content) => SinTramite(content) ? "" : "Radicado ";

    /// <summary>Texto de cada tarjeta tal como se imprime (lo que verifican las pruebas).</summary>
    internal static IReadOnlyList<TrackingTarjeta> Tarjetas(TrackingPdfContent content) => TrackingPdfTarjetas.Tarjetas(content);

    public byte[] Generate(TrackingPdfContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var cabecera = Cabecera(content, DateTimeOffset.UtcNow);
        var tarjetas = Tarjetas(content);
        var ficha = TrackingPdfTarjetas.Ficha(content.Header, SinTramite(content));

        return Document.Create(doc =>
        {
            doc.Page(page =>
            {
                TabularReportPdfGenerator.ConfigurePage(page, landscape: false, header =>
                {
                    header.Item().Text(t => t.Span("Trámites").FontSize(9).FontColor(Color.FromHex(Muted)));
                    header.Item().Text(t => t.Span(cabecera[0]).Bold().FontSize(15));
                    header.Item().Text(t => t.Span(cabecera[1]).FontSize(9).FontColor(Color.FromHex(Muted)));
                }, footer => footer.Span($"{EtiquetaRadicado(content)}{content.Header.Radicado}"));

                page.Content().PaddingHorizontal(FlitDocumentTheme.MarginCm, Unit.Centimetre).PaddingVertical(8).Column(col =>
                {
                    col.Spacing(12);
                    col.Item().Element(c => PintarFicha(c, ficha));
                    if (content.Aviso is { } aviso)
                        col.Item().Element(c => PintarAviso(c, aviso));
                    if (tarjetas.Count == 0)
                    {
                        col.Item().Element(PintarTarjetaVacia);
                        return;
                    }

                    col.Item().Column(linea =>
                    {
                        for (var i = 0; i < tarjetas.Count; i++)
                        {
                            var (t, primera, ultima) = (tarjetas[i], i == 0, i == tarjetas.Count - 1);
                            linea.Item().Element(c => PintarTarjeta(c, t, primera, ultima));
                        }
                    });
                });
            });
        }).GeneratePdf();
    }

    // ── Ficha ──────────────────────────────────────────────────────────────

    internal static void PintarFicha(IContainer c, IReadOnlyList<(string Etiqueta, string Valor, uint Columnas)> ficha) =>
        c.Layers(l =>
        {
            l.Layer().Svg(s => TrackingPdfSvg.Recuadro(s.Width, s.Height, FondoFicha, TrackingPdfSvg.Riel, TrackingPdfSvg.RadioTarjeta));
            l.PrimaryLayer().Padding(10).Table(t =>
            {
                t.ColumnsDefinition(cols =>
                {
                    cols.RelativeColumn();
                    cols.RelativeColumn();
                    cols.RelativeColumn();
                });
                foreach (var (etiqueta, valor, columnas) in ficha)
                    t.Cell().ColumnSpan(columnas).PaddingRight(12).PaddingBottom(6).Element(x => CampoApilado(x, etiqueta, valor));
            });
        });

    private static void PintarAviso(IContainer c, TrackingPdfAviso aviso) =>
        c.Layers(l =>
        {
            l.Layer().Svg(s => TrackingPdfSvg.Recuadro(s.Width, s.Height, FondoDocumento, TrackingPdfSvg.Riel, TrackingPdfSvg.RadioTarjeta));
            l.PrimaryLayer().Padding(10).Column(col =>
            {
                col.Spacing(3);
                col.Item().Text(aviso.Titulo).FontSize(Texto).Bold().FontColor(Color.FromHex(TrackingPdfSvg.Azul));
                col.Item().Text(aviso.Explicacion).FontSize(Texto).FontColor(Color.FromHex(Tinta));
                if (!string.IsNullOrEmpty(aviso.Responsable))
                    col.Item().Element(x => CampoEnLinea(x, "Responsable", aviso.Responsable));
            });
        });

    private static void CampoApilado(IContainer c, string etiqueta, string valor) =>
        c.Column(col =>
        {
            col.Item().Text(etiqueta).FontSize(Texto).FontFamily(FlitDocumentTheme.FontMedium).FontColor(Color.FromHex(EtiquetaTenue));
            col.Item().Text(valor).FontSize(Texto).FontFamily(FlitDocumentTheme.FontMedium).FontColor(Color.FromHex(Tinta));
        });

    // ── Tarjetas ───────────────────────────────────────────────────────────

    private static void PintarTarjeta(IContainer c, TrackingTarjeta t, bool primera, bool ultima) =>
        c.EnsureSpace(Math.Min(EstimarAlto(t), TopeEnsureSpace)).Layers(l =>
        {
            l.Layer().Svg(s => TrackingPdfSvg.Fila(s.Width, s.Height, primera, ultima, t.Vigente, Separacion));
            l.PrimaryLayer().PaddingLeft(TrackingPdfSvg.AnchoRiel).PaddingTop(primera ? 0 : Separacion).Padding(10).Column(col =>
            {
                col.Spacing(4);
                col.Item().Row(r =>
                {
                    r.RelativeItem().AlignMiddle().Text(t.Titulo).FontSize(Texto).Bold().FontColor(Color.FromHex(TrackingPdfSvg.Azul));
                    if (t.Vigente)
                        r.AutoItem().Element(PintarVigente);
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
                    col.Item().Element(x => PintarBloqueDocumento(x, t.Archivo));
                else if (!string.IsNullOrWhiteSpace(t.Detalle))
                    col.Item().Element(x => CampoEnLinea(x, "Detalle", t.Detalle));
                if (t.Motivo is not null)
                    col.Item().Element(x => CampoEnLinea(x, "Observación", t.Motivo));
            });
        });

    /// <summary>Dato en línea como en pantalla: etiqueta a la izquierda (columna fija, 60 % de opacidad) y valor a la derecha.</summary>
    internal static void CampoEnLinea(IContainer c, string etiqueta, string valor) =>
        c.Row(r =>
        {
            r.ConstantItem(EtiquetaEnLinea).Text(etiqueta).FontSize(Texto).FontFamily(FlitDocumentTheme.FontMedium).FontColor(Color.FromHex(EtiquetaTenue));
            r.RelativeItem().Text(valor).FontSize(Texto).FontFamily(FlitDocumentTheme.FontMedium).FontColor(Color.FromHex(Tinta));
        });

    private static void PintarBloqueDocumento(IContainer c, string? archivo) =>
        c.Layers(l =>
        {
            l.Layer().Svg(s => TrackingPdfSvg.Recuadro(s.Width, s.Height, FondoDocumento, TrackingPdfSvg.Riel, TrackingPdfSvg.RadioTarjeta));
            l.PrimaryLayer().Padding(8).Column(col =>
            {
                col.Item().Text("Documento").FontSize(Texto).FontFamily(FlitDocumentTheme.FontMedium).FontColor(Color.FromHex(TrackingPdfSvg.Azul));
                col.Item().Text(string.IsNullOrWhiteSpace(archivo) ? Vacio : archivo)
                    .FontSize(Texto).FontFamily(FlitDocumentTheme.FontMedium).FontColor(Color.FromHex(TrackingPdfSvg.Azul));
            });
        });

    internal static void PintarVigente(IContainer c) =>
        c.Layers(l =>
        {
            l.Layer().Svg(s => TrackingPdfSvg.Pildora(s.Width, s.Height));
            l.PrimaryLayer().PaddingVertical(2).PaddingLeft(16).PaddingRight(12).Text("Vigente")
                .FontSize(8).FontFamily(FlitDocumentTheme.FontMedium).FontColor(Color.FromHex(VerdeTexto));
        });

    private static void PintarTarjetaVacia(IContainer c) =>
        c.Layers(l =>
        {
            l.Layer().Svg(s => TrackingPdfSvg.Fila(s.Width, s.Height, primera: true, ultima: true, vigente: true, 0));
            l.PrimaryLayer().PaddingLeft(TrackingPdfSvg.AnchoRiel).Padding(10).Column(col =>
            {
                col.Item().Text(SinMovimientos).FontSize(Texto).Bold().FontColor(Color.FromHex(TrackingPdfSvg.Azul));
                col.Item().Text("Este trámite todavía no registra movimientos.").FontSize(Texto).FontColor(Color.FromHex(EtiquetaTenue));
            });
        });

    // ── Estimación de alto (solo para EnsureSpace; prefiere pasarse poco) ──

    internal static float AnchoTexto =>
        (float)(FlitDocumentTheme.Page.Width - (2 * FlitDocumentTheme.MarginCm * FlitDocumentTheme.CmToPt)) - TrackingPdfSvg.AnchoRiel - 20f;

    private static float AnchoValorEnLinea => AnchoTexto - EtiquetaEnLinea;

    internal static int Lineas(string? texto, float tamano, float ancho)
    {
        if (string.IsNullOrEmpty(texto))
            return 0;
        var porLinea = Math.Max(8, (int)(ancho / (tamano * 0.55f)));
        return (int)Math.Ceiling(texto.Length / (double)porLinea);
    }

    internal static float EstimarAlto(TrackingTarjeta t)
    {
        const float linea = 12.5f;
        // El título puede ser largo (un evento sin «: » usa todo el texto); la píldora «Vigente» le quita ancho.
        var filas = Math.Max(1, Lineas(t.Titulo, Texto * 1.1f, AnchoTexto - (t.Vigente ? 70f : 0f))) * 12f;
        var mitad = ((AnchoValorEnLinea - 18f) / 2f) - 10f;
        if (t.Quien is not null || t.Compania is not null)
            filas += Math.Max(Lineas(t.Quien, Texto, mitad - 70f), Lineas(t.Compania, Texto, mitad - 70f)) * linea;
        filas += linea; // fecha (+ responsable)
        filas += t.EsDocumento ? 40f : Lineas(t.Detalle, Texto, AnchoValorEnLinea) * linea;
        filas += t.Motivo is null ? 0 : Lineas(t.Motivo, Texto, AnchoValorEnLinea) * linea;
        return 20f + filas + (4f * 4) + Separacion;
    }
}
