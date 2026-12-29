using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Flit.Admin.Application.Plataforma.OtTariff;
using Flit.Admin.Domain.Plataforma.OtTariff;
using Flit.Infrastructure.Documents.BulkTramites;

namespace Flit.Infrastructure.Documents.OtTariffs;

/// <summary>
/// Lector de la plantilla de tarifario OT (HU #15293) sobre DocumentFormat.OpenXml SAX.
/// Sin ClosedXML/EPPlus. No evalúa fórmulas. NO APLICA → NULL. Página como texto.
/// </summary>
internal sealed partial class OtTariffXlsxParser : IOtTariffXlsxParser
{
    private const int MaxFileBytes = 5 * 1024 * 1024;
    private const int MaxUncompressedBytes = 20 * 1024 * 1024;
    private const int MaxZipEntries = 200;
    private const int MaxScannedRows = 10_000;
    private const int MaxDataRows = 5_000;

    private static readonly byte[] ZipSignature = [0x50, 0x4B, 0x03, 0x04];

    public OtTariffParseResult Parse(Stream xlsx)
    {
        ArgumentNullException.ThrowIfNull(xlsx);

        if (xlsx.CanSeek)
        {
            if (xlsx.Length > MaxFileBytes)
                return OtTariffParseResult.Rejected("archivo_invalido");
            xlsx.Position = 0;
        }

        using var buffer = new MemoryStream();
        if (!TryCopyWithLimit(xlsx, buffer, MaxFileBytes))
            return OtTariffParseResult.Rejected("archivo_invalido");

        buffer.Position = 0;
        if (!HasZipSignature(buffer))
            return OtTariffParseResult.Rejected("archivo_invalido");

        buffer.Position = 0;
        if (!IsPackageSizeSane(buffer))
            return OtTariffParseResult.Rejected("archivo_invalido");

        buffer.Position = 0;
        try
        {
            using var document = SpreadsheetDocument.Open(buffer, isEditable: false);
            return Read(document);
        }
#pragma warning disable CA1031
        catch (Exception)
#pragma warning restore CA1031
        {
            return OtTariffParseResult.Rejected("archivo_invalido");
        }
    }

    private static OtTariffParseResult Read(SpreadsheetDocument document)
    {
        var workbookPart = document.WorkbookPart;
        if (workbookPart?.Workbook?.Sheets is null)
            return OtTariffParseResult.Rejected("archivo_invalido");

        var sheet = workbookPart.Workbook.Sheets.Elements<Sheet>()
            .FirstOrDefault(s => string.Equals(s.Name?.Value, OtTariffTemplateCatalog.SheetName, StringComparison.Ordinal));
        if (sheet?.Id?.Value is null
            || workbookPart.GetPartById(sheet.Id.Value) is not WorksheetPart worksheetPart)
        {
            return OtTariffParseResult.Rejected("archivo_invalido");
        }

        var sharedStrings = ReadSharedStrings(workbookPart);
        string? title = null;
        var headerRead = false;
        var rows = new List<OtTariffParsedRow>();
        var scanned = 0;

        using var reader = OpenXmlReader.Create(worksheetPart);
        while (reader.Read())
        {
            if (reader.ElementType != typeof(Row) || !reader.IsStartElement)
                continue;

            if (++scanned > MaxScannedRows)
                return OtTariffParseResult.Rejected("archivo_invalido");

            var row = (Row)reader.LoadCurrentElement()!;
            var index = (int)(row.RowIndex?.Value ?? 0);
            var cells = ReadCells(row, sharedStrings);

            if (index == 1 || (title is null && index <= 1))
            {
                title = Cell(cells, 0);
                continue;
            }

            if (index == 4 || (!headerRead && index >= 4 && index < 5))
            {
                if (!HeaderMatches(cells))
                    return OtTariffParseResult.Rejected("archivo_invalido");
                headerRead = true;
                continue;
            }

            if (!headerRead || index < 5)
                continue;

            var procedureCode = Cell(cells, 0);
            if (string.IsNullOrWhiteSpace(procedureCode))
                continue;

            if (rows.Count >= MaxDataRows)
                return OtTariffParseResult.Rejected("archivo_invalido");

            if (!TryParseRow(cells, out var parsed) || parsed is null)
                return OtTariffParseResult.Rejected("archivo_invalido");

            rows.Add(parsed);
        }

        if (!headerRead || string.IsNullOrWhiteSpace(title))
            return OtTariffParseResult.Rejected("archivo_invalido");

        var match = TitleRegex().Match(title.Trim());
        if (!match.Success)
            return OtTariffParseResult.Rejected("archivo_invalido");

        if (!short.TryParse(match.Groups["year"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var year))
            return OtTariffParseResult.Rejected("archivo_invalido");

        return OtTariffParseResult.Ok(
            title.Trim(),
            match.Groups["ot"].Value.Trim(),
            year,
            match.Groups["code"].Value.Trim(),
            rows);
    }

    private static bool TryParseRow(Dictionary<int, string> cells, out OtTariffParsedRow? row)
    {
        row = null;
        var procedureCode = Cell(cells, 0).Trim();
        var vehicleClass = Cell(cells, 3).Trim();
        var flitType = Cell(cells, 5).Trim();
        if (procedureCode.Length == 0 || vehicleClass.Length == 0 || flitType.Length == 0)
            return false;

        if (!TryConcept(Cell(cells, 6), out var organism)
            || !TryConcept(Cell(cells, 7), out var ministry)
            || !TryConcept(Cell(cells, 8), out var runt)
            || !TryConcept(Cell(cells, 9), out var cupl)
            || !TryConcept(Cell(cells, 10), out var license)
            || !TryConcept(Cell(cells, 11), out var species)
            || !TryConcept(Cell(cells, 12), out var issue)
            || !TryConcept(Cell(cells, 13), out var permit)
            || !TryConcept(Cell(cells, 14), out var taxi)
            || !TryConcept(Cell(cells, 15), out var card)
            || !TryTotal(Cell(cells, 16), out var total)
            || !TryConcept(Cell(cells, 17), out var sum))
        {
            return false;
        }

        var control = Cell(cells, 18).Trim();
        if (control.Length == 0)
        {
            control = total is null ? "FALTA TOTAL" : total == 0 ? "TOTAL EN CERO" : "OK";
        }

        if (!OtTariffTemplateCatalog.ControlStatuses.Contains(control))
            return false;

        var variant = Cell(cells, 2).Trim();
        if (variant.Length > 120)
            return false;

        row = new OtTariffParsedRow
        {
            TemplateProcedureCode = Truncate(procedureCode, 60),
            ProcedureName = NullIfEmpty(Truncate(Cell(cells, 1).Trim(), 150)),
            Variant = variant,
            VehicleClassCode = Truncate(vehicleClass, 40),
            DocumentName = NullIfEmpty(Truncate(Cell(cells, 4).Trim(), 200)),
            FlitTypeRaw = Truncate(flitType, 60),
            OrganismRightsCop = organism,
            MinistryRightsCop = ministry,
            RuntRightsCop = runt,
            CuplCop = cupl,
            LicenseOrPlateCop = license,
            PlateSpeciesCop = species,
            PlateIssueCop = issue,
            ProvisionalPermitCop = permit,
            TaxiStickersCop = taxi,
            OperationCardCop = card,
            TotalCop = total,
            ConceptsSumCop = sum,
            ControlStatus = control,
            SourcePage = NullIfEmpty(Truncate(Cell(cells, 19).Trim(), 40)),
            Observation = NullIfEmpty(Truncate(Cell(cells, 20).Trim(), 500)),
        };
        return true;
    }

    private static bool TryConcept(string raw, out long? value)
    {
        value = null;
        var text = raw.Trim();
        if (text.Length == 0
            || string.Equals(text, OtTariffTemplateCatalog.NotApplicable, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!TryMoney(text, out var amount) || amount < 0)
            return false;
        value = amount;
        return true;
    }

    private static bool TryTotal(string raw, out long? value)
    {
        value = null;
        var text = raw.Trim();
        if (text.Length == 0)
            return true;
        if (!TryMoney(text, out var amount) || amount < 0)
            return false;
        value = amount;
        return true;
    }

    private static bool TryMoney(string text, out long amount)
    {
        amount = 0;
        var normalized = text.Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace(".", string.Empty, StringComparison.Ordinal)
            .Replace(",", string.Empty, StringComparison.Ordinal);
        return long.TryParse(normalized, NumberStyles.Integer, CultureInfo.InvariantCulture, out amount);
    }

    private static bool HeaderMatches(Dictionary<int, string> cells)
    {
        var expected = OtTariffTemplateCatalog.Headers;
        for (var i = 0; i < expected.Count; i++)
        {
            if (!string.Equals(Cell(cells, i).Trim(), expected[i], StringComparison.Ordinal))
                return false;
        }

        return true;
    }

    private static string Cell(Dictionary<int, string> cells, int column) =>
        cells.TryGetValue(column, out var value) ? value : string.Empty;

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

    private static bool TryCopyWithLimit(Stream source, MemoryStream destination, int maxBytes)
    {
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = source.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (destination.Length + read > maxBytes)
                return false;
            destination.Write(chunk, 0, read);
        }

        return true;
    }

    private static bool HasZipSignature(MemoryStream buffer)
    {
        Span<byte> head = stackalloc byte[4];
        return buffer.Length >= 4 && buffer.Read(head) == 4 && head.SequenceEqual(ZipSignature);
    }

    private static bool IsPackageSizeSane(MemoryStream buffer)
    {
        try
        {
            using var zip = new ZipArchive(buffer, ZipArchiveMode.Read, leaveOpen: true);
            if (zip.Entries.Count > MaxZipEntries)
                return false;

            long total = 0;
            foreach (var entry in zip.Entries)
            {
                total += entry.Length;
                if (total > MaxUncompressedBytes)
                    return false;
            }

            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    private static List<string> ReadSharedStrings(WorkbookPart workbookPart)
    {
        var values = new List<string>();
        var part = workbookPart.SharedStringTablePart;
        if (part is null)
            return values;

        using var reader = OpenXmlReader.Create(part);
        while (reader.Read())
        {
            if (reader.ElementType == typeof(SharedStringItem) && reader.IsStartElement)
                values.Add(reader.LoadCurrentElement()?.InnerText ?? string.Empty);
        }

        return values;
    }

    private static Dictionary<int, string> ReadCells(Row row, List<string> sharedStrings)
    {
        var cells = new Dictionary<int, string>();
        var fallback = 0;
        foreach (var cell in row.Elements<Cell>())
        {
            var column = BulkTramitesXlsxParser.ColumnIndex(cell.CellReference?.Value);
            if (column < 0)
                column = fallback;
            fallback = column + 1;
            cells[column] = CellText(cell, sharedStrings);
        }

        return cells;
    }

    private static string CellText(Cell cell, List<string> sharedStrings)
    {
        var type = cell.DataType?.Value;
        if (type == CellValues.SharedString)
        {
            return int.TryParse(cell.CellValue?.Text, out var index) && index >= 0 && index < sharedStrings.Count
                ? sharedStrings[index]
                : string.Empty;
        }

        if (type == CellValues.InlineString)
            return cell.InlineString?.InnerText ?? string.Empty;

        if (type == CellValues.Boolean)
            return cell.CellValue?.Text == "1" ? "TRUE" : "FALSE";

        return cell.CellValue?.Text ?? string.Empty;
    }

    [GeneratedRegex(
        @"^Tarifas\s+(?<ot>.+?)\s+(?<year>\d{4})\s+\(c[oó]digo\s+(?<code>[A-Za-z0-9]+)\)\s*$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex TitleRegex();
}
