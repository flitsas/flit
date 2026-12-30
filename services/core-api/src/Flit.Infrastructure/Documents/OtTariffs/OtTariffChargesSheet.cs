using System.Globalization;
using Flit.Admin.Domain.Plataforma.OtTariff;
using Flit.Admin.Domain.Plataforma.VehicleTariff;

namespace Flit.Infrastructure.Documents.OtTariffs;

/// <summary>Hoja «Cobros adicionales» (contrato §2.4 y §3.6). La retención en la fuente no se importa.</summary>
internal static class OtTariffChargesSheet
{
    private const int HeaderRow = 4;

    /// <summary>Error de una fracción que se atribuye a la coma flotante de Excel.</summary>
    private const decimal FloatNoise = 0.000000001m;

    private static readonly string[] Headers =
        new[] { "CONCEPTO", "¿APLICA? *", "TRÁMITES", "CLASE", "TIPO DE VALOR", "VALOR", "OBSERVACIÓN" }
            .Select(VehicleTariffClassText.Normalize).ToArray();

    private static readonly Dictionary<string, string> Applies = new(StringComparer.Ordinal)
    {
        ["SI"] = OtAdditionalChargeCatalog.Si,
        ["NO APLICA"] = OtAdditionalChargeCatalog.NoAplica,
        ["POR CONFIRMAR"] = OtAdditionalChargeCatalog.PorConfirmar,
    };

    private static readonly Dictionary<string, string> ValueTypes = new(StringComparer.Ordinal)
    {
        ["FIJO"] = OtAdditionalChargeCatalog.Fijo,
        ["POR ANO"] = OtAdditionalChargeCatalog.PorAnio,
        ["PORCENTAJE DEL AVALUO"] = OtAdditionalChargeCatalog.PorcentajeAvaluo,
        ["SEGUN LIQUIDACION"] = OtAdditionalChargeCatalog.SegunLiquidacion,
    };

    public static (List<OtTariffParsedCharge> Charges, int OmittedWithholding, string? Error) Read(
        OtTariffWorkbook workbook, List<OtTariffCellIssue> issues)
    {
        var charges = new List<OtTariffParsedCharge>();
        var withholding = 0;
        var headerRead = false;
        foreach (var row in workbook.Rows(OtTariffTemplateCatalog.ChargesSheetName, issues))
        {
            if (row.Index < HeaderRow || Enumerable.Range(0, Headers.Length).All(row.IsBlank))
                continue;

            if (!headerRead)
            {
                // Con otros encabezados, cada valor podría caer en la columna equivocada.
                var wrong = Enumerable.Range(0, Headers.Length)
                    .Where(c => row.Index != HeaderRow || VehicleTariffClassText.Normalize(row.Raw(c)) != Headers[c])
                    .ToList();
                if (wrong.Count > 0)
                {
                    wrong.ForEach(c => row.Report(c, OtTariffIssueReasons.FueraDeLista));
                    return (charges, withholding, null);
                }

                headerRead = true;
                continue;
            }

            if (OtAdditionalChargeKey.IsWithholding(row.Raw(0)))
            {
                withholding++;
                continue;
            }

            if (charges.Count >= OtAdditionalChargeCatalog.MaxCharges)
                return (charges, withholding, "limite_cobros");
            charges.Add(ParseRow(row));
        }

        return (charges, withholding, null);
    }

    private static OtTariffParsedCharge ParseRow(OtTariffSheetRow row)
    {
        var concept = OtTariffText.SingleSpaced(row.Required(0));
        if (Math.Max(concept.Length, OtAdditionalChargeKey.Normalize(concept).Length) > OtAdditionalChargeCatalog.MaxConceptLength)
            row.Report(0, OtTariffIssueReasons.FueraDeRango);

        var applies = OneOf(row, 1, Applies);
        var procedures = OtTariffText.SingleSpaced(row.Text(2));
        if (procedures.Length > OtAdditionalChargeCatalog.MaxProceduresLength)
            row.Report(2, OtTariffIssueReasons.FueraDeRango);

        var classCode = VehicleTariffClassText.Normalize(row.Text(3));
        var valueType = OneOf(row, 4, ValueTypes);
        var observation = OtTariffText.Clean(row.Text(6));
        var (amount, rate) = applies == OtAdditionalChargeCatalog.NoAplica ? (null, null) : ReadValue(row, valueType);

        return new OtTariffParsedCharge
        {
            SourceRow = row.Index,
            Concept = concept,
            Applies = applies,
            ProceduresText = procedures,
            VehicleClassCode = classCode.Length == 0 ? OtAdditionalChargeCatalog.TodasLasClases : classCode,
            ValueType = valueType,
            AmountCop = amount,
            Rate = rate,
            Observation = observation.Length == 0
                ? null
                : OtTariffText.Truncate(observation, OtAdditionalChargeCatalog.MaxObservationLength),
        };
    }

    private static string OneOf(OtTariffSheetRow row, int column, Dictionary<string, string> values)
    {
        var text = row.Required(column);
        if (text.Length == 0)
            return string.Empty;
        if (values.TryGetValue(VehicleTariffClassText.Normalize(text), out var value))
            return value;
        row.Report(column, OtTariffIssueReasons.FueraDeLista);
        return string.Empty;
    }

    /// <summary>Sin valor publicado queda en null: nunca en cero.</summary>
    private static (long? Amount, decimal? Rate) ReadValue(OtTariffSheetRow row, string valueType)
    {
        const int column = 5;
        switch (valueType)
        {
            case OtAdditionalChargeCatalog.Fijo or OtAdditionalChargeCatalog.PorAnio:
                return (row.Money(column), null);
            case OtAdditionalChargeCatalog.PorcentajeAvaluo:
                return (null, ReadRate(row, column));
            case OtAdditionalChargeCatalog.SegunLiquidacion:
                if (row.TryRead(column, out var cell) && !string.IsNullOrWhiteSpace(cell.Text))
                    row.Report(column, OtTariffIssueReasons.FueraDeLista);
                return (null, null);
            default:
                return (null, null);
        }
    }

    /// <summary>
    /// Excel guarda 1 % como 0.01. Un porcentaje escrito como texto o como 1 entero no se adivina.
    /// </summary>
    private static decimal? ReadRate(OtTariffSheetRow row, int column)
    {
        if (!row.TryRead(column, out var cell) || string.IsNullOrWhiteSpace(cell.Text))
            return null;

        if (cell.Kind != OtTariffCellKind.Number
            || !decimal.TryParse(cell.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            row.Report(column, OtTariffIssueReasons.NoNumerico);
            return null;
        }

        var rate = decimal.Round(value, OtAdditionalChargeCatalog.RateDecimals);
        if (value < 0)
            row.Report(column, OtTariffIssueReasons.Negativo);
        else if (value > 1 || Math.Abs(value - rate) > FloatNoise)
            row.Report(column, OtTariffIssueReasons.FueraDeRango);
        return rate;
    }
}
