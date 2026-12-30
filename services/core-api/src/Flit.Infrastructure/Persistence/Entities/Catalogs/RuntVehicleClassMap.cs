namespace Flit.Infrastructure.Persistence.Entities.Catalogs;

/// <summary>Mapa clase RUNT normalizada → clase canónica — <c>catalogs.runt_vehicle_class_maps</c>.</summary>
public sealed class RuntVehicleClassMap
{
    public Guid Id { get; set; }

    public string RuntClassNormalized { get; set; } = string.Empty;

    public Guid VehicleTariffClassId { get; set; }

    public bool IsActive { get; set; } = true;

    public string ExternalRefs { get; set; } = "{}";

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }

    public Guid? DeletedBy { get; set; }

    public VehicleTariffClass? VehicleTariffClass { get; set; }
}
