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
/// PDF individual del tracking: membrete FLIT, cabecera mínima (título, radicado, fecha de generación y, en la
/// trazabilidad de identidad, la persona validada) y una fila por movimiento visible con los 11 campos, en el orden
/// que recibe (ascendente). Carta horizontal. Sin movimientos: una sola fila con la identificación y «Sin movimientos»;
/// no es un error. El texto libre (descripción y motivo) pasa por <see cref="TrackingPdfSaneo"/>; los datos de personas, compañías, radicado, placa y fechas no se tocan.
/// </summary>
public sealed class TrackingPdfGenerator : ITrackingPdfGenerator
{
    // Mismos tonos que los demás reportes en PDF (TabularReportPdfGenerator); el azul de marca sale del tema.
    private const string Ink = FlitDocumentTheme.DarkNavy;
    private const string Muted = "#59677D";
    private const string Track = "#EEF1F6";
    private const string Hairline = "#DFE5ED";

    public const string SinMovimientos = "Sin movimientos";
    public const string Vacio = "—";

    /// <summary>Encabezados de las 11 columnas, en el orden de la demo de la épica.</summary>
    public static readonly IReadOnlyList<string> Headers =
    [
        "Radicado", "Placa", "Cliente / compañía", "OT", "Tipo de movimiento", "De → a / descripción",
        "Fecha y hora", "Quién", "Compañía del actor", "Motivo / causa", "Responsable",
    ];

    private static readonly float[] AnchosRelativos = [1.1f, 0.8f, 1.3f, 1.2f, 1.3f, 2.0f, 1.1f, 1.2f, 1.2f, 1.4f, 1.2f];

    static TrackingPdfGenerator()
    {
        Settings.License = LicenseType.Community;
    }

    /// <summary>
    /// Texto de cada fila tal como se imprime (11 celdas, «—» donde no hay dato, fecha en hora de Colombia).
    /// Es lo que pinta <see cref="Generate"/>; las pruebas lo verifican sin extraer el PDF.
    /// </summary>
    internal static IReadOnlyList<IReadOnlyList<string>> Tabla(TrackingPdfContent content)
    {
        var h = content.Header;
        if (content.Rows.Count == 0)
            return [Celdas(h, Vacio, SinMovimientos, Vacio, null, null, null, null)];

        return content.Rows
            .Select(r => Celdas(h, r.Tipo, r.Detalle, FlitDocumentDate.Format(r.Fecha), r.Quien, r.CompaniaActor, r.Motivo, r.Responsable))
            .ToList();
    }

    /// <summary>Líneas de la cabecera mínima.</summary>
    internal static IReadOnlyList<string> Cabecera(TrackingPdfContent content, DateTimeOffset generado)
    {
        var lineas = new List<string>
        {
            content.Titulo,
            $"Radicado {content.Header.Radicado}  ·  Generado: {FlitDocumentDate.Format(generado)}",
        };
        if (!string.IsNullOrWhiteSpace(content.Header.Identificacion))
            lineas.Add($"Identificación: {content.Header.Identificacion}");
        return lineas;
    }

    private static List<string> Celdas(
        TrackingPdfHeader h, string tipo, string detalle, string fecha,
        string? quien, string? compania, string? motivo, string? responsable) =>
        new[]
        {
            h.Radicado, h.Placa, h.Cliente, h.Ot, tipo,
            TrackingPdfSaneo.Limpio(detalle), // texto libre
            fecha, quien, compania,
            TrackingPdfSaneo.Limpio(motivo), // texto libre
            responsable,
        }
            .Select(v => string.IsNullOrWhiteSpace(v) ? Vacio : v!)
            .ToList();

    public byte[] Generate(TrackingPdfContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var cabecera = Cabecera(content, DateTimeOffset.UtcNow);
        var filas = Tabla(content);

        return Document.Create(doc =>
        {
            doc.Page(page =>
            {
                TabularReportPdfGenerator.ConfigurePage(page, landscape: true, header =>
                {
                    header.Item().Text(t => t.Span("Trámites").FontSize(9).FontColor(Color.FromHex(Muted)));
                    header.Item().Text(t => t.Span(cabecera[0]).Bold().FontSize(15));
                    foreach (var linea in cabecera.Skip(1))
                        header.Item().Text(t => t.Span(linea).FontSize(9).FontColor(Color.FromHex(Muted)));
                }, footer => footer.Span($"Radicado {content.Header.Radicado}"));

                page.Content().PaddingHorizontal(FlitDocumentTheme.MarginCm, Unit.Centimetre).PaddingVertical(8).Table(t =>
                {
                    t.ColumnsDefinition(c =>
                    {
                        foreach (var w in AnchosRelativos)
                            c.RelativeColumn(w);
                    });
                    t.Header(hd =>
                    {
                        foreach (var label in Headers)
                            hd.Cell().Background(Color.FromHex(Track)).Border(0.5f).BorderColor(Color.FromHex(Hairline))
                                .Padding(2).Text(x => x.Span(label).FontSize(6.5f).Bold());
                    });
                    foreach (var fila in filas)
                        foreach (var celda in fila)
                            t.Cell().Border(0.5f).BorderColor(Color.FromHex(Hairline)).Padding(2)
                                .Text(celda).FontSize(6.5f).FontColor(Color.FromHex(Ink));
                });
            });
        }).GeneratePdf();
    }
}
