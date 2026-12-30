using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Flit.Admin.Domain.Plataforma.OtTariff;
using Flit.Admin.Domain.Plataforma.VehicleTariff;
using Flit.Infrastructure.Documents.BulkTramites;

namespace Flit.Infrastructure.Documents.OtTariffs;

/// <summary>
/// Hojas del libro de tarifas leídas con SAX, por nombre. El tope de filas es del archivo entero, no de
/// cada hoja (SP-3).
/// </summary>
internal sealed class OtTariffWorkbook
{
    private const int MaxScannedRows = 10_000;
    private const int MaxCellsPerRow = 200;
    private const int MaxSharedStrings = 100_000;

    private readonly CancellationToken _cancellationToken;
    private readonly List<string> _sharedStrings;
    private readonly Dictionary<string, WorksheetPart> _sheets = new(StringComparer.Ordinal);
    private int _scannedRows;

    private OtTariffWorkbook(WorkbookPart workbookPart, CancellationToken cancellationToken)
    {
        _cancellationToken = cancellationToken;
        _sharedStrings = ReadSharedStrings(workbookPart, cancellationToken);
    }

    /// <summary>
    /// Abre las hojas que se usan. Null si dos se llaman igual salvo mayúsculas, tildes o espacios:
    /// no se sabría cuál leer (C-3).
    /// </summary>
    public static OtTariffWorkbook? Open(
        WorkbookPart workbookPart, IEnumerable<string> usedSheets, CancellationToken cancellationToken)
    {
        var workbook = new OtTariffWorkbook(workbookPart, cancellationToken);
        var sheets = workbookPart.Workbook!.Sheets!.Elements<Sheet>()
            .ToLookup(s => VehicleTariffClassText.Normalize(s.Name?.Value), StringComparer.Ordinal);
        foreach (var name in usedSheets)
        {
            var matches = sheets[VehicleTariffClassText.Normalize(name)].Take(2).ToList();
            if (matches.Count == 0)
                continue;
            if (matches is not [{ Id.Value: { } sheetId }]
                || workbookPart.GetPartById(sheetId) is not WorksheetPart worksheetPart)
            {
                return null;
            }

            workbook._sheets[name] = worksheetPart;
        }

        return workbook;
    }

    public bool Has(string sheetName) => _sheets.ContainsKey(sheetName);

    /// <summary>
    /// Filas de la hoja, celda a celda: una fila desmesurada se corta por conteo, sin cargarla entera (SP-3).
    /// </summary>
    public IEnumerable<OtTariffSheetRow> Rows(string sheetName, List<OtTariffCellIssue> issues)
    {
        using var reader = OpenXmlReader.Create(_sheets[sheetName]);
        Dictionary<int, OtTariffCell>? cells = null;
        var index = 0;
        var cellsInRow = 0;
        var nextColumn = 0;

        while (reader.Read())
        {
            if (!reader.IsStartElement)
                continue;

            if (reader.ElementType == typeof(Row))
            {
                if (cells is not null)
                    yield return new OtTariffSheetRow(sheetName, index, cells, issues);

                _cancellationToken.ThrowIfCancellationRequested();
                if (++_scannedRows > MaxScannedRows)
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
                cells[column] = ToCell(cell);
            }
        }

        if (cells is not null)
            yield return new OtTariffSheetRow(sheetName, index, cells, issues);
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

    private OtTariffCell ToCell(Cell cell)
    {
        var type = cell.DataType?.Value;
        var value = cell.CellValue?.Text ?? string.Empty;
        var hasFormula = cell.CellFormula is not null;
        if (type == CellValues.Error)
            return new OtTariffCell(string.Empty, OtTariffCellKind.Error, hasFormula);

        // Un resultado de texto vacío ("") viene con t="str"; sin él, el libro no se ha calculado.
        if (hasFormula && (cell.CellValue is null || (value.Length == 0 && type != CellValues.String)))
            return new OtTariffCell(string.Empty, OtTariffCellKind.FormulaWithoutValue, hasFormula);

        if (type == CellValues.SharedString)
        {
            return new OtTariffCell(
                _sharedStrings[int.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture)],
                OtTariffCellKind.Text,
                hasFormula);
        }

        if (type == CellValues.InlineString)
            return new OtTariffCell(cell.InlineString?.InnerText ?? string.Empty, OtTariffCellKind.Text, hasFormula);
        if (type == CellValues.Boolean)
            return new OtTariffCell(value == "1" ? "TRUE" : "FALSE", OtTariffCellKind.Text, hasFormula);
        return new OtTariffCell(
            value,
            type is null || type == CellValues.Number ? OtTariffCellKind.Number : OtTariffCellKind.Text,
            hasFormula);
    }
}

internal enum OtTariffCellKind
{
    Text,
    Number,
    Error,
    FormulaWithoutValue,
}

internal readonly record struct OtTariffCell(string Text, OtTariffCellKind Kind, bool HasFormula);

/// <summary>Lee las celdas de una fila y anota las que no se pueden usar, hasta el tope del archivo.</summary>
internal readonly struct OtTariffSheetRow(
    string sheet, int index, Dictionary<int, OtTariffCell> cells, List<OtTariffCellIssue> issues)
{
    public int Index => index;

    public void Report(int column, string reason)
    {
        if (issues.Count < OtTariffTemplateCatalog.MaxCellIssues)
            issues.Add(new OtTariffCellIssue(sheet, index, OtTariffTemplateCatalog.ColumnLetter(column), reason));
    }

    /// <summary>Contenido sin validar; vacío si la celda no existe o es un error.</summary>
    public string Raw(int column) => Cell(column).Text;

    public OtTariffCell Cell(int column) =>
        cells.TryGetValue(column, out var cell) ? cell : new OtTariffCell(string.Empty, OtTariffCellKind.Text, false);

    /// <summary>Vacía o con resultado <c>""</c>. Un error o una fórmula sin resultado no es un vacío.</summary>
    public bool IsBlank(int column) =>
        Cell(column) is { Kind: not (OtTariffCellKind.Error or OtTariffCellKind.FormulaWithoutValue) } cell
        && string.IsNullOrWhiteSpace(cell.Text);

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

    public long? Money(int column)
    {
        if (!TryRead(column, out var cell) || string.IsNullOrWhiteSpace(cell.Text))
            return null;

        var reason = cell.Kind == OtTariffCellKind.Number
            ? OtTariffMoney.FromNumber(cell.Text, out var amount)
            : OtTariffMoney.FromText(cell.Text, out amount);
        if (reason is null)
            return amount;
        Report(column, reason);
        return null;
    }

    /// <summary>False si la celda es un error de Excel o una fórmula sin resultado; queda anotada.</summary>
    public bool TryRead(int column, out OtTariffCell cell)
    {
        cell = Cell(column);
        if (cell.Kind == OtTariffCellKind.Error)
            Report(column, OtTariffIssueReasons.ErrorExcel);
        else if (cell.Kind == OtTariffCellKind.FormulaWithoutValue)
            Report(column, OtTariffIssueReasons.FormulaSinValor);
        else
            return true;
        return false;
    }
}
