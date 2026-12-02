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
/// PDF individual del tracking: membrete FLIT, cabecera con radicado/placa/cliente/OT/responsable y una
/// fila por movimiento visible, en el orden que recibe (ascendente). Carta horizontal (7 columnas).
/// Sin movimientos: dice «Sin movimientos» con radicado e identificación; no es un error.
/// </summary>
public sealed class TrackingPdfGenerator : ITrackingPdfGenerator
{
    private const string Ink = "#162744";
    private const string Muted = "#59677D";
    private const string Track = "#EEF1F6";
    private const string Hairline = "#DFE5ED";

    public const string SinMovimientos = "Sin movimientos";

    private static readonly string[] Headers =
    [
        "Radicado", "Placa", "Cliente / compañía", "OT", "Tipo de movimiento", "De → a / descripción",
        "Fecha y hora", "Quién", "Compañía del actor", "Motivo / causa", "Responsable",
    ];

    private const string Vacio = "—";

    static TrackingPdfGenerator()
    {
        Settings.License = LicenseType.Community;
    }

    public byte[] Generate(TrackingPdfContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var h = content.Header;

        return Document.Create(doc =>
        {
            doc.Page(page =>
            {
                TabularReportPdfGenerator.ConfigurePage(page, landscape: true, header =>
                {
                    header.Item().Text(t => t.Span("Trámites").FontSize(9).FontColor(Color.FromHex(Muted)));
                    header.Item().Text(t => t.Span(content.Titulo).Bold().FontSize(15));
                    header.Item().Text(t => t.Span($"Radicado {h.Radicado}  ·  Generado: {FlitDocumentDate.Format(DateTimeOffset.UtcNow)}")
                        .FontSize(9).FontColor(Color.FromHex(Muted)));
                }, footer => footer.Span($"Radicado {h.Radicado}"));

                page.Content().PaddingHorizontal(FlitDocumentTheme.MarginCm, Unit.Centimetre).PaddingVertical(8).Table(t =>
                {
                    t.ColumnsDefinition(c =>
                    {
                        foreach (var w in new[] { 1.1f, 0.8f, 1.3f, 1.2f, 1.3f, 2.0f, 1.1f, 1.2f, 1.2f, 1.4f, 1.2f })
                            c.RelativeColumn(w);
                    });
                    t.Header(hd =>
                    {
                        foreach (var label in Headers)
                            hd.Cell().Background(Color.FromHex(Track)).Border(0.5f).BorderColor(Color.FromHex(Hairline))
                                .Padding(2).Text(x => x.Span(label).FontSize(6.5f).Bold());
                    });

                    if (content.Rows.Count == 0)
                    {
                        // Sin movimientos: una sola fila con la identificación y la descripción; no es un error.
                        Fila(t, h, Vacio, SinMovimientos, Vacio, null, null, null, null);
                        return;
                    }

                    foreach (var r in content.Rows)
                        Fila(t, h, r.Tipo, r.Detalle, FlitDocumentDate.Format(r.Fecha), r.Quien, r.CompaniaActor, r.Motivo, r.Responsable);
                });
            });
        }).GeneratePdf();
    }

    private static void Fila(
        TableDescriptor t, TrackingPdfHeader h, string tipo, string detalle, string fecha,
        string? quien, string? compania, string? motivo, string? responsable)
    {
        Td(t, h.Radicado);
        Td(t, h.Placa);
        Td(t, h.Cliente);
        Td(t, h.Ot);
        Td(t, tipo);
        Td(t, detalle);
        Td(t, fecha);
        Td(t, quien);
        Td(t, compania);
        Td(t, motivo);
        Td(t, responsable);
    }

    private static void Td(TableDescriptor table, string? value) =>
        table.Cell().Border(0.5f).BorderColor(Color.FromHex(Hairline)).Padding(3)
            .Text(string.IsNullOrWhiteSpace(value) ? Vacio : value).FontSize(6.5f);
}
