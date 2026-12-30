using Flit.Admin.Application.Plataforma.MontosAnuales;
using Flit.Admin.Domain.Plataforma.FlitService;
using Flit.Admin.Domain.Plataforma.MontosAnuales;

namespace Flit.Admin.Application.Plataforma.FlitService;

public sealed class GetFlitServiceTariffYearHandler(ICompanyFlitServiceTariffRepository repository)
{
    public async Task<(FlitServiceTariffYearResponse? Year, MontosAnualesError? Error)> HandleAsync(
        Guid tenantId,
        int year,
        CancellationToken cancellationToken = default)
    {
        var (company, error) = await CheckAsync(repository, tenantId, year, cancellationToken).ConfigureAwait(false);
        if (company is null)
            return (null, error);

        var items = await repository.ListAsync(tenantId, (short)year, cancellationToken).ConfigureAwait(false);
        return (new FlitServiceTariffYearResponse(tenantId, company.Name, year, items.Select(ToResponse).ToList()), null);
    }

    /// <summary>Año y compañía admitidos, igual al leer que al guardar.</summary>
    internal static async Task<(FlitServiceCompany? Company, MontosAnualesError? Error)> CheckAsync(
        ICompanyFlitServiceTariffRepository repository,
        Guid tenantId,
        int year,
        CancellationToken cancellationToken)
    {
        if (!MontosAnualesReglas.AnioValido(year))
            return (null, MontosAnualesError.Invalido(MontosAnualesErrors.AnioInvalido));

        var company = await repository.GetCompanyAsync(tenantId, cancellationToken).ConfigureAwait(false);
        if (company is null)
            return (null, MontosAnualesError.NoEncontrado(FlitServiceTariffErrors.CompaniaNoEncontrada));
        if (company.IsPersonaNatural)
            return (null, MontosAnualesError.Invalido(FlitServiceTariffErrors.CompaniaNoAplica));
        return await repository.YearExistsAsync((short)year, cancellationToken).ConfigureAwait(false)
            ? (company, null)
            : (null, MontosAnualesError.NoEncontrado(MontosAnualesErrors.AnioNoEncontrado));
    }

    private static FlitServiceTariffItemResponse ToResponse(FlitServiceTariffItem item) =>
        new(item.ProcedureTypeId, item.Code, item.Name, item.Family, item.IsActive, item.AmountCop, item.RowVersion, item.UpdatedAt);
}

public sealed class UpdateFlitServiceTariffsHandler(
    ICompanyFlitServiceTariffRepository repository,
    GetFlitServiceTariffYearHandler reader)
{
    public const int MaxItems = 200;

    public async Task<(FlitServiceTariffYearResponse? Year, MontosAnualesError? Error)> HandleAsync(
        Guid tenantId,
        int year,
        UpdateFlitServiceTariffsRequest request,
        Guid actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var items = request.Items ?? [];
        if (MontosAnualesReglas.AnioValido(year) && MontosAnualesReglas.Tamano(items.Count, MaxItems) is { } tamano)
            return (null, tamano);

        var (company, error) = await GetFlitServiceTariffYearHandler
            .CheckAsync(repository, tenantId, year, cancellationToken)
            .ConfigureAwait(false);
        if (company is null)
            return (null, error);

        var (changes, invalid) = await ValidateAsync(items, cancellationToken).ConfigureAwait(false);
        if (invalid is not null)
            return (null, invalid);

        try
        {
            await repository.SaveAsync(tenantId, (short)year, changes, actorId, cancellationToken).ConfigureAwait(false);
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
                MontoAnualReferencia.Compania => MontosAnualesError.NoEncontrado(FlitServiceTariffErrors.CompaniaNoEncontrada),
                _ => MontosAnualesError.Invalido(FlitServiceTariffErrors.TipoNoEncontrado, ex.ItemIndex),
            });
        }

        return await reader.HandleAsync(tenantId, year, cancellationToken).ConfigureAwait(false);
    }

    private async Task<(List<FlitServiceTariffChange> Changes, MontosAnualesError? Error)> ValidateAsync(
        IReadOnlyList<FlitServiceTariffChangeRequest?> items,
        CancellationToken cancellationToken)
    {
        var ids = items.Where(i => i is not null).Select(i => i!.ProcedureTypeId).ToHashSet();
        var types = await repository.GetProcedureTypesAsync(ids, cancellationToken).ConfigureAwait(false);
        var seen = new HashSet<Guid>();
        var changes = new List<FlitServiceTariffChange>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i] is not { } item || !types.TryGetValue(item.ProcedureTypeId, out var active))
                return (changes, MontosAnualesError.Invalido(FlitServiceTariffErrors.TipoNoEncontrado, i));
            if (!seen.Add(item.ProcedureTypeId))
                return (changes, MontosAnualesError.Invalido(FlitServiceTariffErrors.TipoDuplicado, i));
            if (!MontosAnualesReglas.TryEnteroONull(item.AmountCop, 0, MontosAnualesReglas.MaximoCop, out var amount))
                return (changes, MontosAnualesError.Invalido(MontosAnualesErrors.MontoInvalido, i));
            if (amount is not null && !active)
                return (changes, MontosAnualesError.Invalido(FlitServiceTariffErrors.TipoInactivo, i));
            changes.Add(new FlitServiceTariffChange(item.ProcedureTypeId, amount, item.RowVersion));
        }

        return (changes, null);
    }
}
