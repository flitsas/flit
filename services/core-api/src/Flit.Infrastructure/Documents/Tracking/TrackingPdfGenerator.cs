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
internal sealed class TrackingPdfGenerator : ITrackingPdfGenerator
{
    private const string Ink = "#162744";
    private const string Muted = "#59677D";
    private const string Track = "#EEF1F6";
    private const string Hairline = "#DFE5ED";

    public const string SinMovimientos = "Sin movimientos";

    private static readonly string[] Headers =
        ["Fecha y hora", "Tipo de movimiento", "Cambio", "Quién", "Compañía del actor", "Motivo / causa", "Responsable"];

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
                    header.Item().Text(t => t.Span(Resumen(h)).FontSize(9).FontColor(Color.FromHex(Muted)));
                }, footer => footer.Span($"Radicado {h.Radicado}"));

                page.Content().PaddingHorizontal(FlitDocumentTheme.MarginCm, Unit.Centimetre).PaddingVertical(8).Column(col =>
                {
                    col.Spacing(10);
                    if (content.Rows.Count == 0)
                    {
                        col.Item().Text(t => t.Span(SinMovimientos).Bold().FontSize(11));
                        col.Item().Text($"Radicado: {h.Radicado}" + (h.Identificacion is null ? "" : $" · Identificación: {h.Identificacion}"))
                            .FontColor(Color.FromHex(Muted));
                        return;
                    }

                    col.Item().Table(t =>
                    {
                        t.ColumnsDefinition(c =>
                        {
                            c.RelativeColumn(1.2f);
                            c.RelativeColumn(1.5f);
                            c.RelativeColumn(2.2f);
                            c.RelativeColumn(1.4f);
                            c.RelativeColumn(1.4f);
                            c.RelativeColumn(2f);
                            c.RelativeColumn(1.3f);
                        });
                        t.Header(hd =>
                        {
                            foreach (var label in Headers)
                                hd.Cell().Background(Color.FromHex(Track)).Border(0.5f).BorderColor(Color.FromHex(Hairline))
                                    .Padding(3).Text(x => x.Span(label).FontSize(8).Bold());
                        });
                        foreach (var r in content.Rows)
                        {
                            Td(t, FlitDocumentDate.Format(r.Fecha));
                            Td(t, r.Tipo);
                            Td(t, r.Detalle);
                            Td(t, r.Quien);
                            Td(t, r.CompaniaActor);
                            Td(t, r.Motivo);
                            Td(t, r.Responsable);
                        }
                    });
                });
            });
        }).GeneratePdf();
    }

    private static string Resumen(TrackingPdfHeader h)
    {
        var partes = new List<string> { $"Radicado: {h.Radicado}" };
        if (!string.IsNullOrWhiteSpace(h.Placa)) partes.Add($"Placa: {h.Placa}");
        if (!string.IsNullOrWhiteSpace(h.Cliente)) partes.Add($"Cliente: {h.Cliente}");
        if (!string.IsNullOrWhiteSpace(h.Ot)) partes.Add($"OT: {h.Ot}");
        if (!string.IsNullOrWhiteSpace(h.Responsable)) partes.Add($"Responsable: {h.Responsable}");
        if (!string.IsNullOrWhiteSpace(h.Identificacion)) partes.Add($"Identificación: {h.Identificacion}");
        return string.Join("  ·  ", partes);
    }

    private static void Td(TableDescriptor table, string? value) =>
        table.Cell().Border(0.5f).BorderColor(Color.FromHex(Hairline)).Padding(3)
            .Text(string.IsNullOrWhiteSpace(value) ? "-" : value).FontSize(8);
}
