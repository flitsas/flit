namespace Flit.Infrastructure.Persistence.Entities.Catalogs;

/// <summary>Código de trámite de plantilla OT — <c>catalogs.ot_tariff_procedure_codes</c> (HU #15293).</summary>
public sealed class OtTariffProcedureCode
{
    public Guid Id { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;

    public string ExternalRefs { get; set; } = "{}";

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }

    public Guid? DeletedBy { get; set; }
}
