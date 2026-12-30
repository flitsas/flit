using Flit.Admin.Application.Plataforma.MontosAnuales;
using Flit.Admin.Domain.Plataforma.MontosAnuales;
using Flit.Admin.Domain.Plataforma.Soat;

namespace Flit.Admin.Application.Plataforma.Soat;

public sealed class GetSoatTariffYearHandler(ISoatTariffRepository repository)
{
    public async Task<(SoatTariffYearResponse? Year, MontosAnualesError? Error)> HandleAsync(
        int year,
        CancellationToken cancellationToken = default)
    {
        if (await CheckAsync(repository, year, cancellationToken).ConfigureAwait(false) is { } error)
            return (null, error);

        var classes = await repository.ListClassesAsync(cancellationToken).ConfigureAwait(false);
        var bands = await repository.ListBandsAsync(cancellationToken).ConfigureAwait(false);
        var items = await repository.ListTariffsAsync((short)year, cancellationToken).ConfigureAwait(false);
        return (new SoatTariffYearResponse(
            year,
            classes.Select(c => new SoatClassResponse(c.Id, c.Code, c.Name, c.IsActive)).ToList(),
            bands.Select(ListSoatBandsHandler.ToResponse).ToList(),
            items.Select(i => new SoatTariffItemResponse(
                i.VehicleTariffClassId, i.SoatDisplacementBandId, i.AmountCop, i.RowVersion, i.UpdatedAt)).ToList()), null);
    }

    internal static async Task<MontosAnualesError?> CheckAsync(
        ISoatTariffRepository repository,
        int year,
        CancellationToken cancellationToken)
    {
        if (!MontosAnualesReglas.AnioValido(year))
            return MontosAnualesError.Invalido(MontosAnualesErrors.AnioInvalido);
        return await repository.YearExistsAsync((short)year, cancellationToken).ConfigureAwait(false)
            ? null
            : MontosAnualesError.NoEncontrado(MontosAnualesErrors.AnioNoEncontrado);
    }
}

public sealed class UpdateSoatTariffsHandler(ISoatTariffRepository repository, GetSoatTariffYearHandler reader)
{
    public const int MaxItems = 500;

    public async Task<(SoatTariffYearResponse? Year, MontosAnualesError? Error)> HandleAsync(
        int year,
        UpdateSoatTariffsRequest request,
        Guid actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var items = request.Items ?? [];
        if (MontosAnualesReglas.AnioValido(year) && MontosAnualesReglas.Tamano(items.Count, MaxItems) is { } tamano)
            return (null, tamano);
        if (await GetSoatTariffYearHandler.CheckAsync(repository, year, cancellationToken).ConfigureAwait(false) is { } error)
            return (null, error);

        var classes = (await repository.ListClassesAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(c => c.Id);
        var bands = (await repository.ListBandsAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(b => b.Id);
        var (changes, invalid) = Validate(items, classes, bands);
        if (invalid is not null)
            return (null, invalid);

        try
        {
            await repository.SaveTariffsAsync((short)year, changes, bands, actorId, cancellationToken).ConfigureAwait(false);
        }
        catch (MontoAnualConcurrencyException ex)
        {
            return (null, MontosAnualesError.Conflicto(ex.ItemIndex));
        }
        catch (MontoAnualReferenceException ex)
        {
            return (null, ex.Referencia switch
            {
                MontoAnualReferencia.Anio => MontosAnualesError.NoEncontrado(MontosAnualesErrors.AnioNoEncontrado),
                MontoAnualReferencia.Clase => MontosAnualesError.Invalido(SoatTariffErrors.ClaseNoEncontrada, ex.ItemIndex),
                _ => MontosAnualesError.Invalido(SoatTariffErrors.TramoNoEncontrado, ex.ItemIndex),
            });
        }

        return await reader.HandleAsync(year, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Con una clase o un tramo inactivo solo se puede retirar.</summary>
    private static (List<SoatTariffChange> Changes, MontosAnualesError? Error) Validate(
        IReadOnlyList<SoatTariffChangeRequest?> items,
        Dictionary<Guid, SoatClassItem> classes,
        Dictionary<Guid, SoatBandItem> bands)
    {
        var seen = new HashSet<(Guid, Guid)>();
        var changes = new List<SoatTariffChange>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i] is not { } item || !classes.TryGetValue(item.VehicleTariffClassId, out var vehicleClass))
                return (changes, MontosAnualesError.Invalido(SoatTariffErrors.ClaseNoEncontrada, i));
            if (!bands.TryGetValue(item.SoatDisplacementBandId, out var band))
                return (changes, MontosAnualesError.Invalido(SoatTariffErrors.TramoNoEncontrado, i));
            if (!seen.Add((vehicleClass.Id, band.Id)))
                return (changes, MontosAnualesError.Invalido(SoatTariffErrors.CeldaDuplicada, i));
            if (!MontosAnualesReglas.TryEnteroONull(item.AmountCop, 1, MontosAnualesReglas.MaximoCop, out var amount))
                return (changes, MontosAnualesError.Invalido(MontosAnualesErrors.MontoInvalido, i));
            if (amount is not null && !vehicleClass.IsActive)
                return (changes, MontosAnualesError.Invalido(SoatTariffErrors.ClaseInactiva, i));
            if (amount is not null && !band.IsActive)
                return (changes, MontosAnualesError.Invalido(SoatTariffErrors.TramoInactivo, i));
            changes.Add(new SoatTariffChange(vehicleClass.Id, band.Id, amount, item.RowVersion));
        }

        return (changes, null);
    }
}
