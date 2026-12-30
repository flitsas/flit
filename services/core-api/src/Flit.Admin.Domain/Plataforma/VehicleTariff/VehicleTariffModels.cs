namespace Flit.Admin.Domain.Plataforma.VehicleTariff;

public sealed class VehicleTariffClassItem
{
    public Guid Id { get; init; }

    public string Code { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public bool IsActive { get; init; }
}

public sealed class RuntVehicleClassMapItem
{
    public Guid Id { get; init; }

    public string RuntClassNormalized { get; init; } = string.Empty;

    public Guid VehicleTariffClassId { get; init; }

    public string VehicleTariffClassCode { get; init; } = string.Empty;

    public bool IsActive { get; init; }
}

public sealed class TransitOfficeVehicleClassMapItem
{
    public Guid Id { get; init; }

    public Guid TransitOfficeId { get; init; }

    public string OtClassNormalized { get; init; } = string.Empty;

    public Guid VehicleTariffClassId { get; init; }

    public string VehicleTariffClassCode { get; init; } = string.Empty;

    public bool IsActive { get; init; }
}

/// <summary>Con <c>VehicleTariffClassId</c> null cambia solo <c>IsActive</c> del mapeo existente.</summary>
public sealed record RuntVehicleClassMapUpsert(string RuntClass, Guid? VehicleTariffClassId, bool IsActive = true);

/// <summary>Con <c>VehicleTariffClassId</c> null cambia solo <c>IsActive</c> del mapeo existente.</summary>
public sealed record TransitOfficeVehicleClassMapUpsert(string OtClass, Guid? VehicleTariffClassId, bool IsActive = true);
