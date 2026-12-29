namespace Flit.Admin.Domain.Plataforma.VehicleTariff;

/// <summary>
/// Catálogo canónico de clases de tarifario y mapas RUNT / organismo (HU #15289).
/// Tablas globales en <c>catalogs</c>; no toca <c>tramites.vehicle_classification_fur</c>
/// ni <c>admin.persona_natural_tariffs</c>.
/// </summary>
public interface IVehicleTariffCatalogRepository
{
    Task<IReadOnlyList<VehicleTariffClassItem>> ListClassesAsync(CancellationToken cancellationToken = default);

    Task<VehicleTariffClassItem?> GetClassByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<bool> ClassCodeExistsAsync(string code, CancellationToken cancellationToken = default);

    Task<VehicleTariffClassItem> CreateClassAsync(
        string code,
        string name,
        bool isActive,
        Guid? createdBy,
        CancellationToken cancellationToken = default);

    Task<VehicleTariffClassItem?> UpdateClassAsync(
        Guid id,
        string? name,
        bool? isActive,
        Guid? updatedBy,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RuntVehicleClassMapItem>> ListRuntMapsAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RuntVehicleClassMapItem>> UpsertRuntMapsAsync(
        IReadOnlyList<RuntVehicleClassMapUpsert> maps,
        Guid? actorId,
        CancellationToken cancellationToken = default);

    Task<bool> TransitOfficeExistsAsync(Guid transitOfficeId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TransitOfficeVehicleClassMapItem>> ListOfficeMapsAsync(
        Guid transitOfficeId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TransitOfficeVehicleClassMapItem>> UpsertOfficeMapsAsync(
        Guid transitOfficeId,
        IReadOnlyList<TransitOfficeVehicleClassMapUpsert> maps,
        Guid? actorId,
        CancellationToken cancellationToken = default);
}
