using System.Globalization;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using Flit.Admin.Application.Plataforma.OtTariff;
using Flit.Admin.Domain.Plataforma.OtTariff;
using Flit.Admin.Domain.Plataforma.VehicleTariff;

namespace Flit.Infrastructure.Documents.OtTariffs;

/// <summary>
/// Lector del tarifario OT sobre DocumentFormat.OpenXml SAX: el Excel de una hoja (HU #15293), con código
/// y año en el título, y el de varias hojas (HU #15316), con hoja Organismo y cobros adicionales.
/// Sin ClosedXML/EPPlus. No evalúa fórmulas: usa el resultado guardado. NO APLICA → NULL. Página como texto.
/// Los rechazos de celda dicen hoja, fila, columna y motivo; nunca el contenido (SP-17).
/// </summary>
internal sealed partial class OtTariffXlsxParser : IOtTariffXlsxParser
{
    private const int MaxTitleLength = 200;
    private const int HeaderRow = 4;
    private const int CodeColumn = 0;
    private const int FirstConceptColumn = 6;

    /// <summary>Lo que la plantilla escribe en TRÁMITE cuando el código no está en el catálogo.</summary>
    private const string InvalidCodeName = "CODIGO NO VALIDO";

    private static readonly string[] UsedSheets =
    [
        OtTariffTemplateCatalog.SheetName,
        OtTariffTemplateCatalog.OrganismSheetName,
        OtTariffTemplateCatalog.ChargesSheetName,
        OtTariffTemplateCatalog.ServicesSheetName,
    ];

    /// <summary>
    /// Columnas con dato propio (todas menos TRÁMITE, TIPO EN FLIT, SUMA y CONTROL). Si la fila no trae código de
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
        try
        {
            // Antes de abrir el libro: un XML hostil tumba el proceso dentro de la librería (S-N1).
            if (!OtTariffPackageGuard.IsSafe(buffer, cancellationToken))
                return Invalid();

            buffer.Position = 0;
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

        var workbook = OtTariffWorkbook.Open(workbookPart, UsedSheets, cancellationToken);
        if (workbook is null || !workbook.Has(OtTariffTemplateCatalog.SheetName))
            return Invalid();

        var issues = new List<OtTariffCellIssue>();
        OtTariffTitle? title = null;
        string? taxFlag = null;
        var isWorkbook = workbook.Has(OtTariffTemplateCatalog.OrganismSheetName);
        var format = isWorkbook ? OtTariffTemplateCatalog.Workbook : OtTariffTemplateCatalog.SingleSheet;
        if (isWorkbook)
        {
            // SP-8: con hoja Organismo no se recurre al título de Tarifas, aunque le falten datos.
            (title, taxFlag, var organismError) = OtTariffOrganismSheet.Read(workbook, issues);
            if (organismError is not null)
                return OtTariffParseResult.Rejected(organismError, format);
        }

        var (rows, singleSheetTitle, emptyConcepts, tariffError) = ReadTariffs(workbook, issues);
        if (tariffError is not null)
            return OtTariffParseResult.Rejected(tariffError, format);

        title ??= ParseTitle(singleSheetTitle);
        if (title is null)
            return Invalid();

        List<OtTariffParsedCharge>? charges = null;
        var omittedWithholding = 0;
        if (workbook.Has(OtTariffTemplateCatalog.ChargesSheetName))
        {
            (charges, omittedWithholding, var chargesError) = OtTariffChargesSheet.Read(workbook, issues);
            if (chargesError is not null)
                return OtTariffParseResult.Rejected(chargesError, format);
        }

        var omittedServices = workbook.Has(OtTariffTemplateCatalog.ServicesSheetName)
            ? workbook.Rows(OtTariffTemplateCatalog.ServicesSheetName, issues)
                .Count(r => r.Index > HeaderRow && (!r.IsBlank(CodeColumn) || HasOwnData(r)))
            : 0;

        return issues.Count > 0
            ? OtTariffParseResult.Rejected("celda_invalida", format, issues)
            : new OtTariffParseResult
            {
                Succeeded = true,
                Title = title.Text,
                Year = title.Year,
                OfficeCode = title.OfficeCode,
                Rows = rows,
                SourceFormat = format,
                TaxFlag = taxFlag,
                Charges = charges,
                EmptyConceptCount = emptyConcepts,
                OmittedServiceCount = omittedServices,
                OmittedRetentionCount = omittedWithholding,
            };
    }

    private static (List<OtTariffParsedRow> Rows, string? Title, int EmptyConcepts, string? Error) ReadTariffs(
        OtTariffWorkbook workbook, List<OtTariffCellIssue> issues)
    {
        string? title = null;
        var headerRead = false;
        var emptyConcepts = 0;
        var rows = new List<OtTariffParsedRow>();
        foreach (var row in workbook.Rows(OtTariffTemplateCatalog.SheetName, issues))
        {
            if (row.Index == 1)
            {
                title = row.Raw(0);
                continue;
            }

            if (row.Index == HeaderRow)
            {
                headerRead = OtTariffTemplateCatalog.Headers
                    .Select((header, i) => string.Equals(row.Raw(i).Trim(), header, StringComparison.Ordinal))
                    .All(matches => matches);
                if (!headerRead)
                    break;
                continue;
            }

            if (!headerRead || row.Index < HeaderRow)
                continue;

            if (row.IsBlank(CodeColumn))
            {
                if (HasOwnData(row))
                    row.Report(CodeColumn, OtTariffIssueReasons.Obligatorio);
                continue;
            }

            if (rows.Count >= OtTariffTemplateCatalog.MaxCurrentRows)
                return (rows, title, emptyConcepts, "limite_filas");
            rows.Add(ParseRow(row));
            emptyConcepts += Enumerable.Range(FirstConceptColumn, 10).Count(row.IsBlank);
        }

        return (rows, title, emptyConcepts, headerRead ? null : "archivo_invalido");
    }

    private static OtTariffTitle? ParseTitle(string? title)
    {
        // SP-1: el largo se comprueba antes de la expresión regular.
        if (string.IsNullOrWhiteSpace(title) || title.Length > MaxTitleLength)
            return null;

        var match = TitleRegex().Match(title.Trim());
        return match.Success
            && short.TryParse(match.Groups["year"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var year)
                ? new OtTariffTitle(title.Trim(), year, match.Groups["code"].Value.Trim())
                : null;
    }

    private static bool HasOwnData(OtTariffSheetRow row) => OwnDataColumns.Any(c => !row.IsBlank(c));

    /// <summary>Las celdas rechazadas quedan anotadas; la fila devuelta solo se usa si no hubo ninguna.</summary>
    private static OtTariffParsedRow ParseRow(OtTariffSheetRow row)
    {
        var variant = row.Limited(2, 120);
        var name = row.Text(1);
        var parsed = new OtTariffParsedRow
        {
            SourceRow = row.Index,
            TemplateProcedureCode = row.Required(CodeColumn),
            ProcedureName = VehicleTariffClassText.Normalize(name) == InvalidCodeName ? null : Optional(name, 150),
            Variant = variant,
            VehicleClassCode = row.Required(3),
            DocumentName = Optional(row.Text(4), 200),
            FlitTypeRaw = variant.Length > 0 ? OtTariffTemplateCatalog.Variante : ReadFlitType(row),
            OrganismRightsCop = Concept(row, 6),
            MinistryRightsCop = Concept(row, 7),
            RuntRightsCop = Concept(row, 8),
            CuplCop = Concept(row, 9),
            LicenseOrPlateCop = Concept(row, 10),
            PlateSpeciesCop = Concept(row, 11),
            PlateIssueCop = Concept(row, 12),
            ProvisionalPermitCop = Concept(row, 13),
            TaxiStickersCop = Concept(row, 14),
            OperationCardCop = Concept(row, 15),
            TotalCop = row.Money(16),
            SourcePage = Optional(row.Text(19), 40),
            Observation = Optional(row.Text(20), 500),
        };

        // D-4: SUMA y CONTROL del archivo no se leen.
        var (sum, control) = OtTariffControl.Compute(parsed.Concepts(), parsed.TotalCop);
        parsed.ConceptsSumCop = sum;
        parsed.ControlStatus = control;
        return parsed;
    }

    /// <summary>En la plantilla es una fórmula: si quedó vacía, el libro no se abrió en Excel tras llenarlo.</summary>
    private static string ReadFlitType(OtTariffSheetRow row)
    {
        const int column = 5;
        if (row.Cell(column).HasFormula && row.IsBlank(column))
        {
            row.Report(column, OtTariffIssueReasons.FormulaSinValor);
            return string.Empty;
        }

        return row.Required(column, 60);
    }

    private static long? Concept(OtTariffSheetRow row, int column) =>
        string.Equals(row.Raw(column).Trim(), OtTariffTemplateCatalog.NotApplicable, StringComparison.OrdinalIgnoreCase)
            ? null
            : row.Money(column);

    private static string? Optional(string value, int max) =>
        value.Length == 0 ? null : OtTariffText.Truncate(value, max);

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

    [GeneratedRegex(
        @"^Tarifas\s+(?<ot>.+?)\s+(?<year>\d{4})\s+\(c[oó]digo\s+(?<code>[A-Za-z0-9]+)\)\s*$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        matchTimeoutMilliseconds: 250)]
    private static partial Regex TitleRegex();
}
