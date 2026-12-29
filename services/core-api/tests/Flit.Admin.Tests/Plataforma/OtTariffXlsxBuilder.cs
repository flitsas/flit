using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Flit.Admin.Tests.Plataforma;

/// <summary>
/// Genera .xlsx sintéticos de la plantilla de 21 columnas (HU #15293).
/// No lee archivos de producción.
/// </summary>
internal static class OtTariffXlsxBuilder
{
    public static readonly string[] Headers =
    [
        "CÓDIGO TRÁMITE *",
        "TRÁMITE",
        "VARIANTE",
        "CLASE *",
        "NOMBRE EN EL DOCUMENTO",
        "TIPO EN FLIT",
        "DERECHOS DEL ORGANISMO",
        "DERECHOS MINISTERIO",
        "DERECHOS RUNT",
        "CUPL (MINISTERIO + RUNT EN UN COBRO)",
        "LICENCIA, TARJETA O LÁMINA",
        "ESPECIE VENAL PLACA",
        "EXPEDICIÓN DE PLACA",
        "PERMISO PROVISIONAL SIN PLACA",
        "AUTOADHESIVOS (TAXI)",
        "TARJETA DE OPERACIÓN",
        "TOTAL *",
        "SUMA DE CONCEPTOS",
        "CONTROL",
        "PÁGINA",
        "OBSERVACIÓN",
    ];

    public static byte[] Valid(
        string officeName,
        short year,
        string officeCode,
        IReadOnlyList<string[]> dataRows,
        string sheetName = "Tarifas",
        IReadOnlyList<string>? headers = null)
    {
        headers ??= Headers;
        using var buffer = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(buffer, SpreadsheetDocumentType.Workbook))
        {
            var workbookPart = document.AddWorkbookPart();
            workbookPart.Workbook = new Workbook();
            var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
            var sheetData = new SheetData();

            sheetData.Append(TextRow(1, [$"Tarifas {officeName} {year} (código {officeCode})"]));
            sheetData.Append(TextRow(2, ["Valores en pesos. NO APLICA suma cero."]));
            sheetData.Append(new Row { RowIndex = 3 });
            sheetData.Append(TextRow(4, headers));

            for (var i = 0; i < dataRows.Count; i++)
            {
                sheetData.Append(TextRow((uint)(i + 5), dataRows[i]));
            }

            worksheetPart.Worksheet = new Worksheet(sheetData);
            worksheetPart.Worksheet.Save();
            workbookPart.Workbook.AppendChild(new Sheets(new Sheet
            {
                Id = workbookPart.GetIdOfPart(worksheetPart),
                SheetId = 1,
                Name = sheetName,
            }));
            workbookPart.Workbook.Save();
        }

        return buffer.ToArray();
    }

    public static string[] BaseRow(
        string procedureCode,
        string procedureName,
        string variant,
        string vehicleClass,
        string documentName,
        string flitType,
        string organismRights,
        string ministryRights,
        string runtRights,
        string total,
        string conceptsSum,
        string control,
        string page,
        string observation) =>
    [
        procedureCode,
        procedureName,
        variant,
        vehicleClass,
        documentName,
        flitType,
        organismRights,
        ministryRights,
        runtRights,
        "NO APLICA",
        "NO APLICA",
        "NO APLICA",
        "NO APLICA",
        "NO APLICA",
        "NO APLICA",
        "NO APLICA",
        total,
        conceptsSum,
        control,
        page,
        observation,
    ];

    private static Row TextRow(uint index, IReadOnlyList<string> values)
    {
        var row = new Row { RowIndex = index };
        for (var c = 0; c < values.Count; c++)
        {
            row.Append(InlineCell(c, index, values[c]));
        }

        return row;
    }

    private static Cell InlineCell(int column, uint row, string value) => new()
    {
        CellReference = ColumnName(column) + row.ToString(CultureInfo.InvariantCulture),
        DataType = CellValues.InlineString,
        InlineString = new InlineString(new Text(value ?? string.Empty)),
    };

    private static string ColumnName(int index)
    {
        var name = string.Empty;
        var current = index + 1;
        while (current > 0)
        {
            var rem = (current - 1) % 26;
            name = ((char)('A' + rem)).ToString(CultureInfo.InvariantCulture) + name;
            current = (current - 1) / 26;
        }

        return name;
    }
}
