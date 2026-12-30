namespace Flit.Admin.Domain.Plataforma.OtTariff;

/// <summary>Fila base cotizable: el rubro organismo usa <see cref="TotalCop"/>.</summary>
public sealed class OtTariffQuoteMatch
{
    public Guid RowId { get; init; }

    public Guid ProcedureTypeId { get; init; }

    public Guid VehicleTariffClassId { get; init; }

    public string TemplateProcedureCode { get; init; } = string.Empty;

    public long TotalCop { get; init; }

    public string ControlStatus { get; init; } = string.Empty;
}
