namespace Flit.Admin.Domain.Plataforma.OtTariff;

/// <summary>Registro vigente con su origen, para compararlo con el archivo.</summary>
public sealed record OtTariffCurrent<T>(Guid Id, string Origin, string ClassCode, T Data);

/// <summary>
/// Compara el archivo con lo vigente (contrato §3.6). Manda el archivo; lo hecho o editado a mano que
/// cambia de valor o se retira se avisa antes de confirmar. Función pura.
/// </summary>
public static class OtTariffImportComparison
{
    public const string Update = "update";
    public const string Retire = "retire";

    /// <summary>Campos comparados, con el nombre del contrato.</summary>
    private static readonly (string Name, Func<OtTariffRowDraft, object?> Value)[] RowFields =
    [
        ("procedureName", r => r.Parsed.ProcedureName),
        ("documentName", r => r.Parsed.DocumentName),
        ("flitTypeRaw", r => r.Parsed.FlitTypeRaw),
        ("procedureTypeId", r => r.ProcedureTypeId),
        ("organismRightsCop", r => r.Parsed.OrganismRightsCop),
        ("ministryRightsCop", r => r.Parsed.MinistryRightsCop),
        ("runtRightsCop", r => r.Parsed.RuntRightsCop),
        ("cuplCop", r => r.Parsed.CuplCop),
        ("licenseOrPlateCop", r => r.Parsed.LicenseOrPlateCop),
        ("plateSpeciesCop", r => r.Parsed.PlateSpeciesCop),
        ("plateIssueCop", r => r.Parsed.PlateIssueCop),
        ("provisionalPermitCop", r => r.Parsed.ProvisionalPermitCop),
        ("taxiStickersCop", r => r.Parsed.TaxiStickersCop),
        ("operationCardCop", r => r.Parsed.OperationCardCop),
        ("totalCop", r => r.Parsed.TotalCop),
        ("sourcePage", r => r.Parsed.SourcePage),
        ("observation", r => r.Parsed.Observation),
    ];

    private static readonly (string Name, Func<OtAdditionalChargeDraft, object?> Value)[] ChargeFields =
    [
        ("concept", c => c.Concept),
        ("applies", c => c.Applies),
        ("proceduresText", c => c.ProceduresText),
        ("valueType", c => c.ValueType),
        ("amountCop", c => c.AmountCop),
        ("rate", c => c.Rate),
        ("observation", c => c.Observation),
    ];

    /// <summary>Mismo grano y mismos datos; SUMA y CONTROL salen de ellos.</summary>
    public static bool SameRow(OtTariffRowDraft left, OtTariffRowDraft right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return left.Grain == right.Grain && RowFields.All(f => Equals(f.Value(left), f.Value(right)));
    }

    public static IReadOnlyList<OtTariffManualChange> ManualRowChanges(
        IEnumerable<OtTariffCurrent<OtTariffRowDraft>> current, IReadOnlyCollection<OtTariffRowDraft> incoming)
    {
        var byGrain = incoming.ToDictionary(r => r.Grain);
        return Compare(
            "row",
            current,
            row => byGrain.GetValueOrDefault(row.Grain),
            RowFields,
            c => $"{c.Data.Parsed.TemplateProcedureCode} · "
                + $"{(c.Data.Parsed.Variant.Length == 0 ? "Fila base" : c.Data.Parsed.Variant)} · {c.ClassCode}",
            r => (r.Parsed.TotalCop, null));
    }

    public static IReadOnlyList<OtTariffManualChange> ManualChargeChanges(
        IEnumerable<OtTariffCurrent<OtAdditionalChargeDraft>> current,
        IReadOnlyCollection<OtAdditionalChargeDraft> incoming)
    {
        var byKey = incoming.ToDictionary(c => c.Key);
        return Compare(
            "charge",
            current,
            charge => byKey.GetValueOrDefault(charge.Key),
            ChargeFields,
            c => string.Join(
                " · ",
                new[]
                {
                    c.Data.Concept,
                    c.Data.ProceduresText,
                    c.ClassCode == OtAdditionalChargeCatalog.TodasLasClases ? "Todas" : c.ClassCode,
                }.Where(x => x.Length > 0)),
            c => (c.AmountCop, c.Rate));
    }

    private static List<OtTariffManualChange> Compare<T>(
        string kind,
        IEnumerable<OtTariffCurrent<T>> current,
        Func<T, T?> findIncoming,
        (string Name, Func<T, object?> Value)[] fields,
        Func<OtTariffCurrent<T>, string> label,
        Func<T, (long? Amount, decimal? Rate)> value)
        where T : class
    {
        var changes = new List<OtTariffManualChange>();
        foreach (var item in current.Where(x => x.Origin != OtTariffOrigins.Import))
        {
            var replacement = findIncoming(item.Data);
            var changed = replacement is null
                ? []
                : fields.Where(f => !Equals(f.Value(item.Data), f.Value(replacement))).Select(f => f.Name).ToArray();
            if (replacement is not null && changed.Length == 0)
                continue;

            var before = value(item.Data);
            var after = replacement is null ? (null, null) : value(replacement);
            changes.Add(new OtTariffManualChange(
                kind,
                item.Id,
                replacement is null ? Retire : Update,
                item.Origin,
                label(item),
                changed,
                before.Amount,
                after.Amount,
                before.Rate,
                after.Rate));
        }

        return changes;
    }
}
