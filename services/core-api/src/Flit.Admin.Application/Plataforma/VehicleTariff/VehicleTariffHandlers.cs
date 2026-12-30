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
        if (code.Length > 40
            || VehicleTariffClassText.HasControlCharacters(code)
            || VehicleTariffClassText.ForbiddenTariffCodes.Contains(code))
        {
            return (null, VehicleTariffErrors.CodigoInvalido);
        }

        if (name.Length > 80 || VehicleTariffClassText.HasControlCharacters(name))
            return (null, VehicleTariffErrors.NombreInvalido);
        if (await repository.ClassCodeExistsAsync(code, cancellationToken).ConfigureAwait(false))
            return (null, VehicleTariffErrors.CodigoDuplicado);

        try
        {
            var created = await repository.CreateClassAsync(code, name, request.IsActive ?? true, createdBy, cancellationToken)
                .ConfigureAwait(false);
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
            if (name.Length == 0)
                return (null, VehicleTariffErrors.NombreObligatorio, false);
            if (name.Length > 80 || VehicleTariffClassText.HasControlCharacters(name))
                return (null, VehicleTariffErrors.NombreInvalido, false);
        }

        var updated = await repository.UpdateClassAsync(id, name, request.IsActive, updatedBy, cancellationToken)
            .ConfigureAwait(false);
        return updated is null
            ? (null, VehicleTariffErrors.ClaseNoEncontrada, true)
            : (VehicleTariffMapper.ToResponse(updated), null, false);
    }
}

/// <summary>Reglas comunes de los mapeos RUNT y de organismo.</summary>
internal static class VehicleTariffMapRules
{
    public const int MaxMapsPerRequest = 500;

    /// <summary>El catálogo entero en una consulta: son pocas clases y la petición trae hasta 500 mapeos.</summary>
    public static async Task<Dictionary<Guid, VehicleTariffClassItem>> LoadClassesAsync(
        IVehicleTariffCatalogRepository repository,
        CancellationToken cancellationToken) =>
        (await repository.ListClassesAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(c => c.Id);

    /// <summary>
    /// Un mapeo activo exige una clase activa: si la petición no trae clase, se mira la guardada.
    /// </summary>
    public static (string? Error, bool NotFound) Validate(
        Dictionary<Guid, VehicleTariffClassItem> classes,
        Guid? requestedClassId,
        bool? isActive,
        Guid? storedClassId)
    {
        if (requestedClassId == Guid.Empty)
            return (VehicleTariffErrors.ClaseTarifarioObligatoria, false);
        if (requestedClassId is null && isActive is null)
            return (VehicleTariffErrors.EstadoObligatorio, false);
        if ((requestedClassId ?? storedClassId) is not { } classId)
            return (VehicleTariffErrors.MapaNoEncontrado, true);

        if (!classes.TryGetValue(classId, out var vehicleClass))
            return (VehicleTariffErrors.ClaseNoEncontrada, true);
        return (isActive ?? true) && !vehicleClass.IsActive
            ? (VehicleTariffErrors.ClaseInactiva, false)
            : (null, false);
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
        if (request.Count > VehicleTariffMapRules.MaxMapsPerRequest)
            return (null, VehicleTariffErrors.LimiteMapeos, false);

        var classes = await VehicleTariffMapRules.LoadClassesAsync(repository, cancellationToken).ConfigureAwait(false);
        var stored = (await repository.ListRuntMapsAsync(cancellationToken).ConfigureAwait(false))
            .ToDictionary(m => m.RuntClassNormalized, m => (Guid?)m.VehicleTariffClassId, StringComparer.Ordinal);
        var upserts = new List<RuntVehicleClassMapUpsert>(request.Count);
        foreach (var item in request)
        {
            var runtClass = VehicleTariffClassText.Normalize(item.RuntClass);
            if (runtClass.Length == 0)
                return (null, VehicleTariffErrors.ClaseRuntObligatoria, false);
            if (runtClass.Length > 80 || VehicleTariffClassText.HasControlCharacters(runtClass))
                return (null, VehicleTariffErrors.ClaseRuntInvalida, false);

            var (error, notFound) = VehicleTariffMapRules.Validate(
                classes, item.VehicleTariffClassId, item.IsActive, stored.GetValueOrDefault(runtClass));
            if (error is not null)
                return (null, error, notFound);

            upserts.Add(new RuntVehicleClassMapUpsert(runtClass, item.VehicleTariffClassId, item.IsActive ?? true));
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
        catch (VehicleTariffMapNotFoundException)
        {
            return (null, VehicleTariffErrors.MapaNoEncontrado, true);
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
        if (request.Count > VehicleTariffMapRules.MaxMapsPerRequest)
            return (null, VehicleTariffErrors.LimiteMapeos, false);

        var classes = await VehicleTariffMapRules.LoadClassesAsync(repository, cancellationToken).ConfigureAwait(false);
        var stored = (await repository.ListOfficeMapsAsync(transitOfficeId, cancellationToken).ConfigureAwait(false))
            .ToDictionary(m => m.OtClassNormalized, m => (Guid?)m.VehicleTariffClassId, StringComparer.Ordinal);
        var upserts = new List<TransitOfficeVehicleClassMapUpsert>(request.Count);
        foreach (var item in request)
        {
            var otClass = VehicleTariffClassText.Normalize(item.OtClass);
            if (otClass.Length == 0)
                return (null, VehicleTariffErrors.ClaseOtObligatoria, false);
            if (otClass.Length > 80 || VehicleTariffClassText.HasControlCharacters(otClass))
                return (null, VehicleTariffErrors.ClaseOtInvalida, false);

            var (error, notFound) = VehicleTariffMapRules.Validate(
                classes, item.VehicleTariffClassId, item.IsActive, stored.GetValueOrDefault(otClass));
            if (error is not null)
                return (null, error, notFound);

            upserts.Add(new TransitOfficeVehicleClassMapUpsert(otClass, item.VehicleTariffClassId, item.IsActive ?? true));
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
        catch (VehicleTariffMapNotFoundException)
        {
            return (null, VehicleTariffErrors.MapaNoEncontrado, true);
        }
        catch (VehicleTariffReferenceException)
        {
            return (null, VehicleTariffErrors.ClaseNoEncontrada, true);
        }
    }
}
