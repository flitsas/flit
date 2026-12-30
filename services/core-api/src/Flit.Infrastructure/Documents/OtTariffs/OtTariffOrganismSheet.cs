using System.Globalization;
using Flit.Admin.Domain.Plataforma.OtTariff;
using Flit.Admin.Domain.Plataforma.VehicleTariff;

namespace Flit.Infrastructure.Documents.OtTariffs;

/// <summary>Hoja «Organismo» del Excel de varias hojas: código, año y marca de impuesto (contrato §3.1).</summary>
internal static class OtTariffOrganismSheet
{
    private const int MaxCodeLength = 10;
    private const int MaxTitleLength = 200;
    private const int Value = 1;

    private static readonly string CodeLabel = Label("Código del organismo");
    private static readonly string NameLabel = Label("Nombre en FLIT");
    private static readonly string YearLabel = Label("Año de las tarifas");
    private static readonly string TaxLabel = Label("Cobra impuesto o semaforización");

    /// <summary>
    /// Los campos se buscan por su etiqueta, no por el número de fila. Una etiqueta repetida es ambigua.
    /// </summary>
    public static (OtTariffTitle? Title, string? TaxFlag, string? Error) Read(
        OtTariffWorkbook workbook, List<OtTariffCellIssue> issues)
    {
        var fields = new Dictionary<string, OtTariffSheetRow>(StringComparer.Ordinal);
        foreach (var row in workbook.Rows(OtTariffTemplateCatalog.OrganismSheetName, issues))
        {
            var label = Label(row.Raw(0));
            if ((label == CodeLabel || label == NameLabel || label == YearLabel || label == TaxLabel)
                && !fields.TryAdd(label, row))
            {
                return (null, null, "archivo_invalido");
            }
        }

        var code = fields.TryGetValue(CodeLabel, out var codeRow) ? WholeNumberOrText(codeRow.Cell(Value)) : string.Empty;
        var yearText = fields.TryGetValue(YearLabel, out var yearRow) ? WholeNumberOrText(yearRow.Cell(Value)) : string.Empty;
        if (code.Length is 0 or > MaxCodeLength
            || !code.All(char.IsAsciiLetterOrDigit)
            || yearText.Length != 4
            || !short.TryParse(yearText, NumberStyles.None, CultureInfo.InvariantCulture, out var year))
        {
            return (null, null, "hoja_organismo_incompleta");
        }

        var name = fields.TryGetValue(NameLabel, out var nameRow) ? OtTariffText.SingleSpaced(nameRow.Raw(Value)) : string.Empty;
        return (
            new OtTariffTitle(BuildTitle(name.Length == 0 ? code : name, year, code), year, code),
            fields.TryGetValue(TaxLabel, out var taxRow) ? ReadTaxFlag(taxRow) : OtAdditionalChargeCatalog.PorConfirmar,
            null);
    }

    private static string ReadTaxFlag(OtTariffSheetRow row)
    {
        if (!row.TryRead(Value, out var cell))
            return OtAdditionalChargeCatalog.PorConfirmar;

        switch (VehicleTariffClassText.Normalize(cell.Text))
        {
            case "SI":
                return "SI";
            case "NO":
                return "NO";
            case "" or "POR CONFIRMAR":
                return OtAdditionalChargeCatalog.PorConfirmar;
            default:
                row.Report(Value, OtTariffIssueReasons.FueraDeLista);
                return OtAdditionalChargeCatalog.PorConfirmar;
        }
    }

    /// <summary>Igual que el título del Excel de una hoja, para que el historial se lea igual.</summary>
    private static string BuildTitle(string name, short year, string code)
    {
        var suffix = string.Create(CultureInfo.InvariantCulture, $" {year} (código {code})");
        return "Tarifas " + OtTariffText.Truncate(name, MaxTitleLength - "Tarifas ".Length - suffix.Length) + suffix;
    }

    /// <summary>El código y el año pueden venir como número (con o sin exponente) o como texto.</summary>
    private static string WholeNumberOrText(OtTariffCell cell)
    {
        var text = cell.Text.Trim();
        return cell.Kind == OtTariffCellKind.Number
            && decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            && number == decimal.Truncate(number)
                ? number.ToString("0", CultureInfo.InvariantCulture)
                : text;
    }

    private static string Label(string text) =>
        VehicleTariffClassText.Normalize(text.Replace("*", string.Empty, StringComparison.Ordinal));
}

/// <summary>Identidad del archivo: a qué organismo y año pertenece.</summary>
internal sealed record OtTariffTitle(string Text, short Year, string OfficeCode);
