using Flit.Admin.Domain.Plataforma.VehicleTariff;

namespace Flit.Admin.Application.Plataforma.VehicleTariff;

public sealed class ListVehicleTariffClassesHandler(IVehicleTariffCatalogRepository repository)
{
    public async Task<IReadOnlyList<VehicleTariffClassResponse>> HandleAsync(CancellationToken cancellationToken = default)
    {
        var items = await repository.ListClassesAsync(cancellationToken).ConfigureAwait(false);
        return items.Select(VehicleTariffMapper.ToResponse).ToList();
    }
}

public sealed class CreateVehicleTariffClassHandler(IVehicleTariffCatalogRepository repository)
{
    public async Task<(VehicleTariffClassResponse? Class, string? Error)> HandleAsync(
        CreateVehicleTariffClassRequest request,
        Guid? createdBy,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var code = VehicleTariffClassText.Normalize(request.Code);
        var name = (request.Name ?? string.Empty).Trim();
        if (code.Length == 0)
            return (null, VehicleTariffErrors.CodigoObligatorio);
        if (name.Length == 0)
            return (null, VehicleTariffErrors.NombreObligatorio);
        if (code.Length > 40 || VehicleTariffClassText.ForbiddenTariffCodes.Contains(code))
            return (null, VehicleTariffErrors.CodigoInvalido);
        if (name.Length > 80)
            return (null, VehicleTariffErrors.NombreObligatorio);
        if (await repository.ClassCodeExistsAsync(code, cancellationToken).ConfigureAwait(false))
            return (null, VehicleTariffErrors.CodigoDuplicado);

        try
        {
            var created = await repository.CreateClassAsync(code, name, createdBy, cancellationToken).ConfigureAwait(false);
            return (VehicleTariffMapper.ToResponse(created), null);
        }
        catch (VehicleTariffDuplicateException)
        {
            return (null, VehicleTariffErrors.CodigoDuplicado);
        }
        catch (VehicleTariffReferenceException)
        {
            return (null, VehicleTariffErrors.ClaseNoEncontrada);
        }
    }
}

public sealed class UpdateVehicleTariffClassHandler(IVehicleTariffCatalogRepository repository)
{
    public async Task<(VehicleTariffClassResponse? Class, string? Error, bool NotFound)> HandleAsync(
        Guid id,
        UpdateVehicleTariffClassRequest request,
        Guid? updatedBy,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        string? name = null;
        if (request.Name is not null)
        {
            name = request.Name.Trim();
            if (name.Length == 0 || name.Length > 80)
                return (null, VehicleTariffErrors.NombreObligatorio, false);
        }

        var updated = await repository.UpdateClassAsync(id, name, request.IsActive, updatedBy, cancellationToken)
            .ConfigureAwait(false);
        return updated is null
            ? (null, VehicleTariffErrors.ClaseNoEncontrada, true)
            : (VehicleTariffMapper.ToResponse(updated), null, false);
    }
}

public sealed class ListRuntVehicleClassMapsHandler(IVehicleTariffCatalogRepository repository)
{
    public async Task<IReadOnlyList<RuntVehicleClassMapResponse>> HandleAsync(CancellationToken cancellationToken = default)
    {
        var items = await repository.ListRuntMapsAsync(cancellationToken).ConfigureAwait(false);
        return items.Select(VehicleTariffMapper.ToResponse).ToList();
    }
}

public sealed class UpsertRuntVehicleClassMapsHandler(IVehicleTariffCatalogRepository repository)
{
    public async Task<(IReadOnlyList<RuntVehicleClassMapResponse>? Maps, string? Error, bool NotFound)> HandleAsync(
        IReadOnlyList<RuntVehicleClassMapRequest>? request,
        Guid? actorId,
        CancellationToken cancellationToken = default)
    {
        if (request is null || request.Count == 0)
            return (null, VehicleTariffErrors.MapaVacio, false);

        var upserts = new List<RuntVehicleClassMapUpsert>(request.Count);
        foreach (var item in request)
        {
            var runtClass = VehicleTariffClassText.Normalize(item.RuntClass);
            if (runtClass.Length == 0 || runtClass.Length > 80)
                return (null, VehicleTariffErrors.ClaseRuntObligatoria, false);
            if (item.VehicleTariffClassId is not { } classId || classId == Guid.Empty)
                return (null, VehicleTariffErrors.ClaseTarifarioObligatoria, false);
            if (await repository.GetClassByIdAsync(classId, cancellationToken).ConfigureAwait(false) is null)
                return (null, VehicleTariffErrors.ClaseNoEncontrada, true);

            upserts.Add(new RuntVehicleClassMapUpsert(runtClass, classId, item.IsActive ?? true));
        }

        try
        {
            var saved = await repository.UpsertRuntMapsAsync(upserts, actorId, cancellationToken).ConfigureAwait(false);
            return (saved.Select(VehicleTariffMapper.ToResponse).ToList(), null, false);
        }
        catch (VehicleTariffDuplicateException)
        {
            return (null, VehicleTariffErrors.MapaDuplicado, false);
        }
        catch (VehicleTariffReferenceException)
        {
            return (null, VehicleTariffErrors.ClaseNoEncontrada, true);
        }
    }
}

public sealed class ListTransitOfficeVehicleClassMapsHandler(IVehicleTariffCatalogRepository repository)
{
    public async Task<(IReadOnlyList<TransitOfficeVehicleClassMapResponse>? Maps, bool NotFound)> HandleAsync(
        Guid transitOfficeId,
        CancellationToken cancellationToken = default)
    {
        if (!await repository.TransitOfficeExistsAsync(transitOfficeId, cancellationToken).ConfigureAwait(false))
            return (null, true);

        var items = await repository.ListOfficeMapsAsync(transitOfficeId, cancellationToken).ConfigureAwait(false);
        return (items.Select(VehicleTariffMapper.ToResponse).ToList(), false);
    }
}

public sealed class UpsertTransitOfficeVehicleClassMapsHandler(IVehicleTariffCatalogRepository repository)
{
    public async Task<(IReadOnlyList<TransitOfficeVehicleClassMapResponse>? Maps, string? Error, bool NotFound)> HandleAsync(
        Guid transitOfficeId,
        IReadOnlyList<TransitOfficeVehicleClassMapRequest>? request,
        Guid? actorId,
        CancellationToken cancellationToken = default)
    {
        if (!await repository.TransitOfficeExistsAsync(transitOfficeId, cancellationToken).ConfigureAwait(false))
            return (null, VehicleTariffErrors.OrganismoNoEncontrado, true);
        if (request is null || request.Count == 0)
            return (null, VehicleTariffErrors.MapaVacio, false);

        var upserts = new List<TransitOfficeVehicleClassMapUpsert>(request.Count);
        foreach (var item in request)
        {
            var otClass = VehicleTariffClassText.Normalize(item.OtClass);
            if (otClass.Length == 0 || otClass.Length > 80)
                return (null, VehicleTariffErrors.ClaseOtObligatoria, false);
            if (item.VehicleTariffClassId is not { } classId || classId == Guid.Empty)
                return (null, VehicleTariffErrors.ClaseTarifarioObligatoria, false);
            if (await repository.GetClassByIdAsync(classId, cancellationToken).ConfigureAwait(false) is null)
                return (null, VehicleTariffErrors.ClaseNoEncontrada, true);

            upserts.Add(new TransitOfficeVehicleClassMapUpsert(otClass, classId, item.IsActive ?? true));
        }

        try
        {
            var saved = await repository.UpsertOfficeMapsAsync(transitOfficeId, upserts, actorId, cancellationToken)
                .ConfigureAwait(false);
            return (saved.Select(VehicleTariffMapper.ToResponse).ToList(), null, false);
        }
        catch (VehicleTariffDuplicateException)
        {
            return (null, VehicleTariffErrors.MapaDuplicado, false);
        }
        catch (VehicleTariffReferenceException)
        {
            return (null, VehicleTariffErrors.ClaseNoEncontrada, true);
        }
    }
}
