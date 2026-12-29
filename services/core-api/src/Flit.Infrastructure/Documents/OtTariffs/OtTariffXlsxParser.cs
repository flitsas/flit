using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Flit.Admin.Application.Plataforma.OtTariff;
using Flit.Admin.Domain.Plataforma.OtTariff;
using Flit.Admin.Domain.Plataforma.VehicleTariff;
using Flit.Infrastructure.Documents.BulkTramites;

namespace Flit.Infrastructure.Documents.OtTariffs;

/// <summary>
/// Lector de la plantilla de tarifario OT (HU #15293) sobre DocumentFormat.OpenXml SAX.
/// Sin ClosedXML/EPPlus. No evalúa fórmulas: usa el resultado guardado. NO APLICA → NULL. Página como texto.
/// Los rechazos de celda dicen hoja, fila, columna y motivo; nunca el contenido (SP-17).
/// </summary>
internal sealed partial class OtTariffXlsxParser : IOtTariffXlsxParser
{
    private const int MaxUncompressedBytes = 20 * 1024 * 1024;
    private const int MaxZipEntries = 200;
    private const int MaxScannedRows = 10_000;
    private const int MaxCellsPerRow = 200;
    private const int MaxSharedStrings = 100_000;
    private const int MaxTitleLength = 200;
    private const int HeaderRow = 4;

    /// <summary>
    /// Columnas con dato propio (todas menos TRÁMITE, SUMA y CONTROL). Si la fila no trae código de
    /// trámite pero sí alguna de estas, se rechaza: no se descarta una tarifa en silencio.
    /// </summary>
    private static readonly int[] OwnDataColumns = [2, 3, 4, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 19, 20];

    private static readonly byte[] ZipSignature = [0x50, 0x4B, 0x03, 0x04];

    public OtTariffParseResult Parse(Stream xlsx, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(xlsx);
        cancellationToken.ThrowIfCancellationRequested();

        if (xlsx.CanSeek)
        {
            if (xlsx.Length > OtTariffTemplateCatalog.MaxFileBytes)
                return Invalid();
            xlsx.Position = 0;
        }

        using var buffer = new MemoryStream();
        if (!TryCopyWithLimit(xlsx, buffer, OtTariffTemplateCatalog.MaxFileBytes))
            return Invalid();

        buffer.Position = 0;
        if (!HasZipSignature(buffer))
            return Invalid();

        buffer.Position = 0;
        if (!IsPackageSizeSane(buffer))
            return Invalid();

        buffer.Position = 0;
        try
        {
            using var document = SpreadsheetDocument.Open(buffer, isEditable: false);
            return Read(document, cancellationToken);
        }
#pragma warning disable CA1031 // Cualquier fallo de lectura es «el archivo no sirve», incluido el timeout de la regex.
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return Invalid();
        }
    }

    private static OtTariffParseResult Invalid() => OtTariffParseResult.Rejected("archivo_invalido");

    private static OtTariffParseResult Read(SpreadsheetDocument document, CancellationToken cancellationToken)
    {
        // SP-6: ni macros ni plantillas o complementos renombrados a .xlsx.
        var workbookPart = document.WorkbookPart;
        if (document.DocumentType != SpreadsheetDocumentType.Workbook
            || workbookPart?.Workbook?.Sheets is null
            || workbookPart.VbaProjectPart is not null)
        {
            return Invalid();
        }

        // C-3: dos hojas que se llaman igual salvo mayúsculas, tildes o espacios son ambiguas.
        var expectedName = VehicleTariffClassText.Normalize(OtTariffTemplateCatalog.SheetName);
        var sheets = workbookPart.Workbook.Sheets.Elements<Sheet>()
            .Where(s => VehicleTariffClassText.Normalize(s.Name?.Value) == expectedName)
            .Take(2)
            .ToList();
        if (sheets is not [{ Id.Value: { } sheetId }]
            || workbookPart.GetPartById(sheetId) is not WorksheetPart worksheetPart)
        {
            return Invalid();
        }

        var sharedStrings = ReadSharedStrings(workbookPart, cancellationToken);
        string? title = null;
        var headerRead = false;
        var rows = new List<OtTariffParsedRow>();
        var issues = new List<OtTariffCellIssue>();

        foreach (var (index, cells) in ReadRows(worksheetPart, sharedStrings, cancellationToken))
        {
            if (index == 1)
            {
                title = Text(cells, 0);
                continue;
            }

            if (index == HeaderRow)
            {
                if (!HeaderMatches(cells))
                    return Invalid();
                headerRead = true;
                continue;
            }

            if (!headerRead || index < HeaderRow)
                continue;

            var reader = new RowReader(index, cells, issues);
            if (IsBlank(cells, 0))
            {
                if (OwnDataColumns.Any(c => !IsBlank(cells, c)))
                    reader.Report(0, OtTariffIssueReasons.Obligatorio);
                continue;
            }

            if (rows.Count >= OtTariffTemplateCatalog.MaxCurrentRows)
                return OtTariffParseResult.Rejected("limite_filas");
            rows.Add(ParseRow(index, reader));
        }

        // SP-1: el largo se comprueba antes de la expresión regular.
        if (!headerRead || string.IsNullOrWhiteSpace(title) || title.Length > MaxTitleLength)
            return Invalid();

        var match = TitleRegex().Match(title.Trim());
        if (!match.Success
            || !short.TryParse(match.Groups["year"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var year))
        {
            return Invalid();
        }

        if (issues.Count > 0)
            return OtTariffParseResult.Rejected("celda_invalida", issues);

        return OtTariffParseResult.Ok(
            title.Trim(),
            match.Groups["ot"].Value.Trim(),
            year,
            match.Groups["code"].Value.Trim(),
            rows);
    }

    /// <summary>Las celdas rechazadas quedan en el lector; la fila devuelta solo se usa si no hubo ninguna.</summary>
    private static OtTariffParsedRow ParseRow(int index, RowReader reader)
    {
        var total = reader.Money(16);
        var control = reader.Text(18);
        if (control.Length == 0)
            control = total is null ? "FALTA TOTAL" : total == 0 ? "TOTAL EN CERO" : "OK";
        else if (!OtTariffTemplateCatalog.ControlStatuses.Contains(control))
            reader.Report(18, OtTariffIssueReasons.FueraDeLista);

        return new OtTariffParsedRow
        {
            SourceRow = index,
            TemplateProcedureCode = reader.Required(0),
            ProcedureName = Optional(reader.Text(1), 150),
            Variant = reader.Limited(2, 120),
            VehicleClassCode = reader.Required(3),
            DocumentName = Optional(reader.Text(4), 200),
            FlitTypeRaw = reader.Required(5, 60),
            OrganismRightsCop = reader.Concept(6),
            MinistryRightsCop = reader.Concept(7),
            RuntRightsCop = reader.Concept(8),
            CuplCop = reader.Concept(9),
            LicenseOrPlateCop = reader.Concept(10),
            PlateSpeciesCop = reader.Concept(11),
            PlateIssueCop = reader.Concept(12),
            ProvisionalPermitCop = reader.Concept(13),
            TaxiStickersCop = reader.Concept(14),
            OperationCardCop = reader.Concept(15),
            TotalCop = total,
            ConceptsSumCop = reader.Concept(17),
            ControlStatus = control,
            SourcePage = Optional(reader.Text(19), 40),
            Observation = Optional(reader.Text(20), 500),
        };
    }

    private static string? Optional(string value, int max) =>
        value.Length == 0 ? null : OtTariffText.Truncate(value, max);

    private static bool HeaderMatches(Dictionary<int, CellData> cells)
    {
        var expected = OtTariffTemplateCatalog.Headers;
        for (var i = 0; i < expected.Count; i++)
        {
            if (!string.Equals(Text(cells, i).Trim(), expected[i], StringComparison.Ordinal))
                return false;
        }

        return true;
    }

    private static string Text(Dictionary<int, CellData> cells, int column) =>
        cells.TryGetValue(column, out var cell) ? cell.Text : string.Empty;

    /// <summary>Vacía o con resultado <c>""</c>. Un error o una fórmula sin resultado no es un vacío.</summary>
    private static bool IsBlank(Dictionary<int, CellData> cells, int column) =>
        !cells.TryGetValue(column, out var cell)
        || cell.Kind is not (CellKind.Error or CellKind.FormulaWithoutValue) && string.IsNullOrWhiteSpace(cell.Text);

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

    private static List<string> ReadSharedStrings(WorkbookPart workbookPart, CancellationToken cancellationToken)
    {
        var values = new List<string>();
        var part = workbookPart.SharedStringTablePart;
        if (part is null)
            return values;

        using var reader = OpenXmlReader.Create(part);
        while (reader.Read())
        {
            if (reader.ElementType != typeof(SharedStringItem) || !reader.IsStartElement)
                continue;

            cancellationToken.ThrowIfCancellationRequested();
            if (values.Count >= MaxSharedStrings)
                throw new InvalidDataException("Demasiadas cadenas compartidas.");
            values.Add(reader.LoadCurrentElement()?.InnerText ?? string.Empty);
        }

        return values;
    }

    /// <summary>
    /// Filas de la hoja, celda a celda: una fila desmesurada se corta por conteo, sin cargarla entera (SP-3).
    /// </summary>
    private static IEnumerable<(int Index, Dictionary<int, CellData> Cells)> ReadRows(
        WorksheetPart worksheetPart,
        List<string> sharedStrings,
        CancellationToken cancellationToken)
    {
        using var reader = OpenXmlReader.Create(worksheetPart);
        Dictionary<int, CellData>? cells = null;
        var index = 0;
        var scanned = 0;
        var cellsInRow = 0;
        var nextColumn = 0;

        while (reader.Read())
        {
            if (!reader.IsStartElement)
                continue;

            if (reader.ElementType == typeof(Row))
            {
                if (cells is not null)
                    yield return (index, cells);

                cancellationToken.ThrowIfCancellationRequested();
                if (++scanned > MaxScannedRows)
                    throw new InvalidDataException("Demasiadas filas.");

                var reference = reader.Attributes.FirstOrDefault(a => a.LocalName == "r").Value;
                index = reference is null ? index + 1 : int.Parse(reference, NumberStyles.None, CultureInfo.InvariantCulture);
                cells = [];
                cellsInRow = 0;
                nextColumn = 0;
            }
            else if (reader.ElementType == typeof(Cell) && cells is not null)
            {
                if (++cellsInRow > MaxCellsPerRow)
                    throw new InvalidDataException("Demasiadas celdas en la fila.");

                var cell = (Cell)reader.LoadCurrentElement()!;
                var column = BulkTramitesXlsxParser.ColumnIndex(cell.CellReference?.Value);
                if (column < 0)
                    column = nextColumn;
                nextColumn = column + 1;
                cells[column] = ToCellData(cell, sharedStrings);
            }
        }

        if (cells is not null)
            yield return (index, cells);
    }

    private static CellData ToCellData(Cell cell, List<string> sharedStrings)
    {
        var type = cell.DataType?.Value;
        var value = cell.CellValue?.Text ?? string.Empty;
        if (type == CellValues.Error)
            return new CellData(string.Empty, CellKind.Error);

        // Un resultado de texto vacío ("") viene con t="str"; sin él, el libro no se ha calculado.
        if (cell.CellFormula is not null
            && (cell.CellValue is null || (value.Length == 0 && type != CellValues.String)))
        {
            return new CellData(string.Empty, CellKind.FormulaWithoutValue);
        }

        if (type == CellValues.SharedString)
        {
            return new CellData(
                sharedStrings[int.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture)],
                CellKind.Text);
        }

        if (type == CellValues.InlineString)
            return new CellData(cell.InlineString?.InnerText ?? string.Empty, CellKind.Text);
        if (type == CellValues.Boolean)
            return new CellData(value == "1" ? "TRUE" : "FALSE", CellKind.Text);
        return new CellData(value, type is null || type == CellValues.Number ? CellKind.Number : CellKind.Text);
    }

    [GeneratedRegex(
        @"^Tarifas\s+(?<ot>.+?)\s+(?<year>\d{4})\s+\(c[oó]digo\s+(?<code>[A-Za-z0-9]+)\)\s*$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        matchTimeoutMilliseconds: 250)]
    private static partial Regex TitleRegex();

    private enum CellKind
    {
        Text,
        Number,
        Error,
        FormulaWithoutValue,
    }

    private readonly record struct CellData(string Text, CellKind Kind);

    /// <summary>Lee las celdas de una fila y anota las que no se pueden usar, hasta el tope del archivo.</summary>
    private readonly struct RowReader(int row, Dictionary<int, CellData> cells, List<OtTariffCellIssue> issues)
    {
        public void Report(int column, string reason)
        {
            if (issues.Count < OtTariffTemplateCatalog.MaxCellIssues)
            {
                issues.Add(new OtTariffCellIssue(
                    OtTariffTemplateCatalog.SheetName, row, OtTariffTemplateCatalog.ColumnLetter(column), reason));
            }
        }

        public string Text(int column) => TryRead(column, out var cell) ? cell.Text.Trim() : string.Empty;

        public string Limited(int column, int max)
        {
            var text = Text(column);
            if (text.Length > max)
                Report(column, OtTariffIssueReasons.FueraDeRango);
            return text;
        }

        public string Required(int column, int max = int.MaxValue)
        {
            if (!TryRead(column, out var cell))
                return string.Empty;

            var text = cell.Text.Trim();
            if (text.Length == 0)
                Report(column, OtTariffIssueReasons.Obligatorio);
            else if (text.Length > max)
                Report(column, OtTariffIssueReasons.FueraDeRango);
            return text;
        }

        public long? Concept(int column) =>
            string.Equals(
                cells.GetValueOrDefault(column).Text?.Trim(),
                OtTariffTemplateCatalog.NotApplicable,
                StringComparison.OrdinalIgnoreCase)
                ? null
                : Money(column);

        public long? Money(int column)
        {
            if (!TryRead(column, out var cell) || string.IsNullOrWhiteSpace(cell.Text))
                return null;

            var reason = cell.Kind == CellKind.Number
                ? OtTariffMoney.FromNumber(cell.Text, out var amount)
                : OtTariffMoney.FromText(cell.Text, out amount);
            if (reason is null)
                return amount;
            Report(column, reason);
            return null;
        }

        /// <summary>False si la celda es un error de Excel o una fórmula sin resultado; queda anotada.</summary>
        private bool TryRead(int column, out CellData cell)
        {
            cell = cells.TryGetValue(column, out var found) ? found : new CellData(string.Empty, CellKind.Text);
            if (cell.Kind == CellKind.Error)
                Report(column, OtTariffIssueReasons.ErrorExcel);
            else if (cell.Kind == CellKind.FormulaWithoutValue)
                Report(column, OtTariffIssueReasons.FormulaSinValor);
            else
                return true;
            return false;
        }
    }
}
