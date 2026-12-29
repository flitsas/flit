namespace Flit.Infrastructure.Persistence.Entities.Catalogs;

/// <summary>Mapa etiqueta de clase del organismo → canónico — <c>catalogs.transit_office_vehicle_class_maps</c>.</summary>
public sealed class TransitOfficeVehicleClassMap
{
    public Guid Id { get; set; }

    public Guid TransitOfficeId { get; set; }

    public string OtClassNormalized { get; set; } = string.Empty;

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

    public TransitOffice? TransitOffice { get; set; }
}
