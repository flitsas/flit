using System.Globalization;
using System.IO.Compression;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Flit.Impuestos.Api.Plataforma;

namespace Flit.Impuestos.Api.Modulos.Reportes;

/// <summary>Un archivo exportado: nombre, tipo de contenido y bytes.</summary>
internal sealed record ArchivoExportado(string Nombre, string ContentType, byte[] Contenido);

/// <summary>
/// Exportación de los reportes de flota (HU #14959 E14, D15): Excel escrito en streaming (<see cref="OpenXmlWriter"/>) de hasta
/// <see cref="FilasPorArchivo"/> filas por archivo; si el resultado pasa de ese tope se parte solo en N archivos con las mismas columnas
/// («parte i de N») dentro de un .zip nombrado con el id de exportación. PDF hasta <see cref="TopePdf"/> filas: por encima, 422
/// <c>PDF_TOPE</c> con el literal del contrato.
/// </summary>
/// <example>
/// <code>
/// var archivo = ExportacionFlota.Excel(definicion.Codigo, columnas, celdas, total, Guid.CreateVersion7());
/// </code>
/// </example>
internal static class ExportacionFlota
{
    public const int FilasPorArchivo = 50_000;
    public const int TopePdf = 1_000;
    public const string CodigoPdfTope = "PDF_TOPE";
    public const string LiteralPdfTope = "El PDF admite hasta 1.000 filas. Usa Excel.";
    public const string CabeceraId = "X-Flit-Exportacion-Id";

    public static void ExigirPdf(int filas)
    {
        if (filas > TopePdf)
            throw new ReglaException(CodigoPdfTope, LiteralPdfTope, StatusCodes.Status422UnprocessableEntity) { Tope = TopePdf };
    }

    public static ArchivoExportado Excel(string codigo, IReadOnlyList<ColumnaReporteDto> columnas, IEnumerable<CeldaReporte[]> filas, int total, Guid id, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(columnas);
        ArgumentNullException.ThrowIfNull(filas);
        var partes = Math.Max(1, (total + FilasPorArchivo - 1) / FilasPorArchivo);
        using var enumerador = filas.GetEnumerator();
        if (partes == 1)
            return new ArchivoExportado($"reporte-impuestos-{codigo}-{id}.xlsx", ExcelReporte.ContentType, Libro(columnas, enumerador, FilasPorArchivo, ct));

        using var zipMemoria = new MemoryStream();
        using (var zip = new ZipArchive(zipMemoria, ZipArchiveMode.Create, leaveOpen: true))
        {
            for (var i = 1; i <= partes; i++)
            {
                var entrada = zip.CreateEntry(string.Create(CultureInfo.InvariantCulture, $"reporte-impuestos-{codigo}-parte-{i}-de-{partes}.xlsx"), CompressionLevel.Fastest);
                using var destino = entrada.Open();
                var bytes = Libro(columnas, enumerador, FilasPorArchivo, ct);
                destino.Write(bytes);
            }
        }

        return new ArchivoExportado($"{id}.zip", "application/zip", zipMemoria.ToArray());
    }

    /// <summary>Un .xlsx con el encabezado y hasta <paramref name="maximo"/> filas tomadas del enumerador (escritura SAX).</summary>
    private static byte[] Libro(IReadOnlyList<ColumnaReporteDto> columnas, IEnumerator<CeldaReporte[]> filas, int maximo, CancellationToken ct)
    {
        using var flujo = new MemoryStream();
        using (var libro = SpreadsheetDocument.Create(flujo, SpreadsheetDocumentType.Workbook))
        {
            var partes = libro.AddWorkbookPart();
            partes.Workbook = new Workbook();
            var hoja = partes.AddNewPart<WorksheetPart>();
            using (var w = OpenXmlWriter.Create(hoja))
            {
                w.WriteStartElement(new Worksheet());
                w.WriteStartElement(new SheetData());
                Fila(w, columnas.Select(c => new CeldaReporte(c.Etiqueta)));
                for (var n = 0; n < maximo && filas.MoveNext(); n++)
                {
                    if (n % 1000 == 0)
                        ct.ThrowIfCancellationRequested();
                    Fila(w, filas.Current);
                }

                w.WriteEndElement();
                w.WriteEndElement();
            }

            partes.Workbook.AppendChild(new Sheets(new Sheet { Id = partes.GetIdOfPart(hoja), SheetId = 1, Name = ExcelReporte.Hoja }));
        }

        return flujo.ToArray();
    }

    private static void Fila(OpenXmlWriter w, IEnumerable<CeldaReporte> celdas)
    {
        w.WriteStartElement(new Row());
        foreach (var c in celdas)
        {
            w.WriteElement(c.Numero is { } n
                ? new Cell { DataType = CellValues.Number, CellValue = new CellValue(n.ToString(CultureInfo.InvariantCulture)) }
                : new Cell { DataType = CellValues.InlineString, InlineString = new InlineString(new Text(c.Texto) { Space = SpaceProcessingModeValues.Preserve }) });
        }

        w.WriteEndElement();
    }
}
