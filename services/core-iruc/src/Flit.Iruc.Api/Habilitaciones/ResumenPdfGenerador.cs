using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>Una fila del resumen tal como la ve la persona: nombre del dato y su valor.</summary>
public sealed record ResumenPdfFila(string? Etiqueta, string? Valor);

/// <summary>Resumen de la consulta rápida (HU #15160): servicio, fecha mostrada y filas. El tenant sale del token, no del cuerpo.</summary>
public sealed record ResumenPdfSolicitud(string? Servicio, string? Fecha, IReadOnlyList<ResumenPdfFila>? Filas);

/// <summary>
/// Arma el PDF del resumen en memoria con QuestPDF (HU #15160). Solo dibuja lo recibido: título, fecha y filas, sin otro
/// contenido. No toca base de datos, proveedor ni disco.
/// </summary>
internal static class ResumenPdfGenerador
{
    public const int MaxFilas = 200;
    public const long MaxBytesCuerpo = 256 * 1024;
    public const string MensajeVacio = "No hay resumen para descargar.";
    private const int MaxTexto = 2000;

    static ResumenPdfGenerador() =>
        // Licencia Community de QuestPDF (la misma que core-api); pendiente de verificación por el Líder Técnico (ver handoff HU #15160).
        QuestPDF.Settings.License = LicenseType.Community;

    /// <summary>Devuelve el mensaje de error o null si el resumen se puede convertir.</summary>
    public static string? Validar(ResumenPdfSolicitud? s)
    {
        var filas = s?.Filas?.Where(f => f is not null && !string.IsNullOrWhiteSpace(f.Etiqueta)).ToList();
        if (s is null || filas is null || filas.Count == 0)
            return MensajeVacio;
        if (s.Filas!.Count > MaxFilas)
            return $"El resumen supera el máximo de {MaxFilas} filas.";
        if ((s.Servicio?.Length ?? 0) > MaxTexto || (s.Fecha?.Length ?? 0) > MaxTexto
            || s.Filas.Any(f => (f?.Etiqueta?.Length ?? 0) > MaxTexto || (f?.Valor?.Length ?? 0) > MaxTexto))
            return "Un texto del resumen es demasiado largo.";
        return null;
    }

    public static byte[] Generar(ResumenPdfSolicitud s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var filas = s.Filas!.Where(f => f is not null && !string.IsNullOrWhiteSpace(f.Etiqueta)).ToList();
        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(40);
            page.DefaultTextStyle(t => t.FontSize(11));
            page.Header().Column(c =>
            {
                c.Item().Text(s.Servicio?.Trim() ?? string.Empty).FontSize(18).Bold();
                c.Item().Text(s.Fecha?.Trim() ?? string.Empty).FontSize(10).FontColor(Colors.Grey.Darken1);
                c.Item().PaddingTop(8).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
            });
            page.Content().PaddingTop(10).Table(t =>
            {
                t.ColumnsDefinition(c => { c.RelativeColumn(2); c.RelativeColumn(3); });
                foreach (var f in filas)
                {
                    t.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(5).Text(f.Etiqueta!.Trim()).SemiBold();
                    t.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(5).Text(f.Valor?.Trim() ?? string.Empty);
                }
            });
        })).GeneratePdf();
    }
}
