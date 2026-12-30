using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Flit.Admin.Application.Plataforma.OtTariff;
using Flit.Admin.Domain.Plataforma.OtTariff;

namespace Flit.Infrastructure.Documents.OtTariffs;

/// <summary>Plantilla vacía de 21 columnas (HU #15293) con DocumentFormat.OpenXml.</summary>
internal sealed class OtTariffXlsxTemplate : IOtTariffXlsxTemplate
{
    public OtTariffTemplateFile Build()
    {
        using var buffer = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(buffer, SpreadsheetDocumentType.Workbook))
        {
            var workbookPart = document.AddWorkbookPart();
            workbookPart.Workbook = new Workbook();
            var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
            var sheetData = new SheetData();
            sheetData.Append(TextRow(1, [OtTariffTemplateCatalog.EmptyTitle]));
            sheetData.Append(TextRow(2, [OtTariffTemplateCatalog.Subtitle]));
            sheetData.Append(new Row { RowIndex = 3 });
            sheetData.Append(TextRow(4, OtTariffTemplateCatalog.Headers));
            worksheetPart.Worksheet = new Worksheet(sheetData);
            worksheetPart.Worksheet.Save();
            workbookPart.Workbook.AppendChild(new Sheets(new Sheet
            {
                Id = workbookPart.GetIdOfPart(worksheetPart),
                SheetId = 1,
                Name = OtTariffTemplateCatalog.SheetName,
            }));
            workbookPart.Workbook.Save();
        }

        return new OtTariffTemplateFile(
            buffer.ToArray(),
            OtTariffTemplateCatalog.SpreadsheetMimetype,
            OtTariffTemplateCatalog.DownloadFileName);
    }

    private static Row TextRow(uint index, IReadOnlyList<string> values)
    {
        var row = new Row { RowIndex = index };
        for (var c = 0; c < values.Count; c++)
        {
            row.Append(new Cell
            {
                CellReference = ColumnName(c) + index.ToString(CultureInfo.InvariantCulture),
                DataType = CellValues.InlineString,
                InlineString = new InlineString(new Text(values[c])),
            });
        }

        return row;
    }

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
