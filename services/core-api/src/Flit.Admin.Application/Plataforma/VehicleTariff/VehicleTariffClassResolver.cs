using Flit.Admin.Domain.Plataforma.VehicleTariff;

namespace Flit.Admin.Application.Plataforma.VehicleTariff;

/// <summary>
/// Resuelve la clase de tarifario (HU #15290). Reutiliza el catálogo de HU #15289.
/// No consulta <c>tramites.vehicle_classification_fur</c> ni <c>admin.persona_natural_tariffs</c>.
/// </summary>
public sealed class VehicleTariffClassResolver(IVehicleTariffCatalogRepository catalog) : IVehicleTariffClassResolver
{
    public async Task<VehicleTariffClassResolution> ResolveAsync(
        VehicleTariffClassResolveRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var runtNormalized = VehicleTariffClassText.Normalize(request.RuntClass);
        if (runtNormalized.Length == 0)
            return VehicleTariffClassResolution.Unavailable();

        var runtMaps = await catalog.ListRuntMapsAsync(cancellationToken).ConfigureAwait(false);
        var runtMap = runtMaps.FirstOrDefault(m =>
            m.IsActive && string.Equals(m.RuntClassNormalized, runtNormalized, StringComparison.Ordinal));
        if (runtMap is null)
            return VehicleTariffClassResolution.Unavailable();

        var runtCanonical = await LoadActiveCanonicalAsync(runtMap.VehicleTariffClassId, cancellationToken)
            .ConfigureAwait(false);
        if (runtCanonical is null)
            return VehicleTariffClassResolution.Unavailable();

        if (request.TransitOfficeId is not { } officeId || officeId == Guid.Empty)
            return Available(runtCanonical);

        var officeMaps = await catalog.ListOfficeMapsAsync(officeId, cancellationToken).ConfigureAwait(false);
        var activeOfficeMaps = officeMaps.Where(m => m.IsActive).ToList();
        var otNormalized = VehicleTariffClassText.Normalize(request.OtClass);

        if (otNormalized.Length > 0)
            return await ApplyOfficeDenominationAsync(
                    runtCanonical,
                    activeOfficeMaps,
                    otNormalized,
                    cancellationToken)
                .ConfigureAwait(false);

        if (activeOfficeMaps.Count == 0)
            return Available(runtCanonical);

        var sameCanonical = activeOfficeMaps.FirstOrDefault(m => m.VehicleTariffClassId == runtCanonical.Id);
        return sameCanonical is null
            ? VehicleTariffClassResolution.Unavailable()
            : Available(runtCanonical);
    }

    private async Task<VehicleTariffClassResolution> ApplyOfficeDenominationAsync(
        VehicleTariffClassItem runtCanonical,
        IReadOnlyList<TransitOfficeVehicleClassMapItem> activeOfficeMaps,
        string otNormalized,
        CancellationToken cancellationToken)
    {
        var namesDifferently = !string.Equals(otNormalized, runtCanonical.Code, StringComparison.Ordinal);
        var officeMap = activeOfficeMaps.FirstOrDefault(m =>
            string.Equals(m.OtClassNormalized, otNormalized, StringComparison.Ordinal));

        if (officeMap is null)
        {
            return namesDifferently
                ? VehicleTariffClassResolution.Unavailable()
                : Available(runtCanonical);
        }

        var officeCanonical = await LoadActiveCanonicalAsync(officeMap.VehicleTariffClassId, cancellationToken)
            .ConfigureAwait(false);
        if (officeCanonical is null)
            return VehicleTariffClassResolution.Unavailable();

        if (officeCanonical.Id != runtCanonical.Id)
            return VehicleTariffClassResolution.Unavailable();

        return Available(officeCanonical);
    }

    private async Task<VehicleTariffClassItem?> LoadActiveCanonicalAsync(
        Guid classId,
        CancellationToken cancellationToken)
    {
        var item = await catalog.GetClassByIdAsync(classId, cancellationToken).ConfigureAwait(false);
        if (item is null || !item.IsActive)
            return null;
        if (VehicleTariffClassText.ForbiddenTariffCodes.Contains(item.Code))
            return null;
        return item;
    }

    private static VehicleTariffClassResolution Available(VehicleTariffClassItem canonical) =>
        VehicleTariffClassResolution.Available(canonical.Id, canonical.Code);
}
