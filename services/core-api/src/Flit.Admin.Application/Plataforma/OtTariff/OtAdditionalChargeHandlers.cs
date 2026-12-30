using Flit.Admin.Application.Plataforma.CompanyTariff;
using Flit.Admin.Domain.Plataforma.OtTariff;

namespace Flit.Admin.Application.Plataforma.OtTariff;

public sealed class ListOtAdditionalChargesHandler(IOtAdditionalChargeRepository repository)
{
    public async Task<(OtAdditionalChargeListResponse? List, string? Error, bool NotFound)> HandleAsync(
        Guid transitOfficeId, int year, CancellationToken cancellationToken = default)
    {
        var (office, error, notFound) = await OtAdditionalChargeRules
            .ResolveScopeAsync(repository, transitOfficeId, year, cancellationToken).ConfigureAwait(false);
        if (office is not { } found)
            return (null, error, notFound);

        var items = await repository.ListCurrentAsync(transitOfficeId, (short)year, cancellationToken).ConfigureAwait(false);
        return (
            new OtAdditionalChargeListResponse(
                transitOfficeId, found.Name, found.Code, (short)year, items.Select(OtAdditionalChargeRules.ToResponse).ToList()),
            null,
            false);
    }
}

public sealed class CreateOtAdditionalChargeHandler(IOtAdditionalChargeRepository repository)
{
    public async Task<(OtAdditionalChargeResponse? Charge, string? Error, bool NotFound)> HandleAsync(
        Guid transitOfficeId,
        int year,
        OtAdditionalChargeRequest request,
        Guid actorId,
        CancellationToken cancellationToken = default)
    {
        var (data, error, notFound) = await OtAdditionalChargeRules
            .ValidateAsync(repository, transitOfficeId, year, request, cancellationToken).ConfigureAwait(false);
        if (data is null)
            return (null, error, notFound);

        return await OtAdditionalChargeRules.TranslateAsync(async () =>
            await repository.CreateAsync(transitOfficeId, (short)year, data, actorId, cancellationToken).ConfigureAwait(false))
            .ConfigureAwait(false);
    }
}

public sealed class UpdateOtAdditionalChargeHandler(IOtAdditionalChargeRepository repository)
{
    public async Task<(OtAdditionalChargeResponse? Charge, string? Error, bool NotFound)> HandleAsync(
        Guid transitOfficeId,
        int year,
        Guid chargeId,
        OtAdditionalChargeRequest request,
        Guid actorId,
        CancellationToken cancellationToken = default)
    {
        var (data, error, notFound) = await OtAdditionalChargeRules
            .ValidateAsync(repository, transitOfficeId, year, request, cancellationToken).ConfigureAwait(false);
        if (data is null)
            return (null, error, notFound);
        if (request.RowVersion is not { } rowVersion)
            return (null, OtAdditionalChargeErrors.RowVersionObligatorio, false);

        return await OtAdditionalChargeRules.TranslateAsync(async () =>
            await repository
                .UpdateAsync(transitOfficeId, (short)year, chargeId, data, rowVersion, actorId, cancellationToken)
                .ConfigureAwait(false))
            .ConfigureAwait(false);
    }
}

public sealed class RetireOtAdditionalChargeHandler(IOtAdditionalChargeRepository repository)
{
    public async Task<(string? Error, bool NotFound)> HandleAsync(
        Guid transitOfficeId,
        int year,
        Guid chargeId,
        long? rowVersion,
        Guid actorId,
        CancellationToken cancellationToken = default)
    {
        var (office, error, notFound) = await OtAdditionalChargeRules
            .ResolveScopeAsync(repository, transitOfficeId, year, cancellationToken).ConfigureAwait(false);
        if (office is null)
            return (error, notFound);
        if (rowVersion is not { } version)
            return (OtAdditionalChargeErrors.RowVersionObligatorio, false);

        var (_, failure, missing) = await OtAdditionalChargeRules.TranslateAsync(async () =>
        {
            await repository
                .RetireAsync(transitOfficeId, (short)year, chargeId, version, actorId, cancellationToken)
                .ConfigureAwait(false);
            return null;
        }).ConfigureAwait(false);
        return (failure, missing);
    }
}

/// <summary>Reglas comunes de los cobros adicionales (contrato §2.4).</summary>
internal static class OtAdditionalChargeRules
{
    public static async Task<((string Name, string? Code)? Office, string? Error, bool NotFound)> ResolveScopeAsync(
        IOtAdditionalChargeRepository repository, Guid transitOfficeId, int year, CancellationToken cancellationToken)
    {
        if (year < CompanyTariffCalendar.MinYear || year > CompanyTariffCalendar.MaxYear)
            return (null, OtAdditionalChargeErrors.AnioInvalido, false);

        var office = await repository.GetTransitOfficeAsync(transitOfficeId, cancellationToken).ConfigureAwait(false);
        if (office is null)
            return (null, OtAdditionalChargeErrors.OrganismoNoEncontrado, true);
        return await repository.YearExistsAsync((short)year, cancellationToken).ConfigureAwait(false)
            ? (office, null, false)
            : (null, OtAdditionalChargeErrors.AnioNoEncontrado, true);
    }

    public static async Task<(OtAdditionalChargeDraft? Data, string? Error, bool NotFound)> ValidateAsync(
        IOtAdditionalChargeRepository repository,
        Guid transitOfficeId,
        int year,
        OtAdditionalChargeRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var (office, scopeError, notFound) = await ResolveScopeAsync(repository, transitOfficeId, year, cancellationToken)
            .ConfigureAwait(false);
        if (office is null)
            return (null, scopeError, notFound);

        var (data, error) = Validate(request);
        if (data is null)
            return (null, error, false);

        // Una clase inactiva no se acepta, tampoco si el cobro ya la tenía.
        return data.VehicleTariffClassId is { } classId
            && !await repository.ClassIsActiveAsync(classId, cancellationToken).ConfigureAwait(false)
                ? (null, OtAdditionalChargeErrors.ClaseDesconocida, false)
                : (data, null, false);
    }

    private static (OtAdditionalChargeDraft? Data, string? Error) Validate(OtAdditionalChargeRequest request)
    {
        var concept = OtTariffText.SingleSpaced(request.Concept);
        var normalized = OtAdditionalChargeKey.Normalize(concept);
        var applies = OtTariffText.Clean(request.Applies).ToUpperInvariant();
        var valueType = OtTariffText.Clean(request.ValueType).ToUpperInvariant();
        var procedures = OtTariffText.SingleSpaced(request.ProceduresText);
        var observation = OtTariffText.Clean(request.Observation);

        if (normalized.Length == 0)
            return (null, OtAdditionalChargeErrors.ConceptoObligatorio);
        if (OtAdditionalChargeKey.IsWithholding(concept))
            return (null, OtAdditionalChargeErrors.ConceptoReservado);
        if (Math.Max(concept.Length, normalized.Length) > OtAdditionalChargeCatalog.MaxConceptLength
            || procedures.Length > OtAdditionalChargeCatalog.MaxProceduresLength
            || observation.Length > OtAdditionalChargeCatalog.MaxObservationLength)
        {
            return (null, OtAdditionalChargeErrors.TextoDemasiadoLargo);
        }

        if (!OtAdditionalChargeCatalog.AppliesValues.Contains(applies))
            return (null, OtAdditionalChargeErrors.AplicaInvalido);
        if (!OtAdditionalChargeCatalog.ValueTypes.Contains(valueType))
            return (null, OtAdditionalChargeErrors.TipoValorInvalido);

        // La plantilla escribe 0 en lo que no aplica: se guarda sin valor.
        var doesNotApply = applies == OtAdditionalChargeCatalog.NoAplica;
        if (!doesNotApply && !ValueFitsType(valueType, request.AmountCop, request.Rate))
            return (null, OtAdditionalChargeErrors.ValorInvalido);

        return (
            new OtAdditionalChargeDraft
            {
                Concept = concept,
                Applies = applies,
                ProceduresText = procedures,
                VehicleTariffClassId = request.VehicleTariffClassId,
                ValueType = valueType,
                AmountCop = doesNotApply ? null : request.AmountCop,
                Rate = doesNotApply ? null : request.Rate,
                Observation = observation.Length == 0 ? null : observation,
            },
            null);
    }

    /// <summary>Importe solo en FIJO y POR_ANIO; tasa solo en PORCENTAJE_AVALUO, como fracción de 0 a 1.</summary>
    private static bool ValueFitsType(string valueType, long? amount, decimal? rate) => valueType switch
    {
        OtAdditionalChargeCatalog.Fijo or OtAdditionalChargeCatalog.PorAnio =>
            rate is null && amount is null or (>= 0 and <= OtTariffTemplateCatalog.MaxAmountCop),
        OtAdditionalChargeCatalog.PorcentajeAvaluo =>
            amount is null
            && (rate is null
                || (rate is >= 0 and <= 1 && decimal.Round(rate.Value, OtAdditionalChargeCatalog.RateDecimals) == rate)),
        _ => amount is null && rate is null,
    };

    public static async Task<(OtAdditionalChargeResponse? Charge, string? Error, bool NotFound)> TranslateAsync(
        Func<Task<OtAdditionalChargeItem?>> write)
    {
        try
        {
            var saved = await write().ConfigureAwait(false);
            return (saved is null ? null : ToResponse(saved), null, false);
        }
        catch (OtAdditionalChargeNotFoundException)
        {
            return (null, OtAdditionalChargeErrors.CobroNoEncontrado, true);
        }
        catch (OtAdditionalChargeReferenceException)
        {
            return (null, OtAdditionalChargeErrors.OrganismoNoEncontrado, true);
        }
        catch (OtAdditionalChargeDuplicateException)
        {
            return (null, OtAdditionalChargeErrors.CobroDuplicado, false);
        }
        catch (OtAdditionalChargeConcurrencyException)
        {
            return (null, OtAdditionalChargeErrors.ConflictoConcurrencia, false);
        }
        catch (OtAdditionalChargeLimitException)
        {
            return (null, OtAdditionalChargeErrors.LimiteCobros, false);
        }
    }

    public static OtAdditionalChargeResponse ToResponse(OtAdditionalChargeItem item) =>
        new(
            item.Id,
            item.TransitOfficeId,
            item.Year,
            item.Data.Concept,
            item.Data.Applies,
            item.Data.ProceduresText,
            item.Data.VehicleTariffClassId,
            item.VehicleClassCode,
            item.Data.ValueType,
            item.Data.AmountCop,
            item.Data.Rate,
            item.Data.Observation,
            item.Data.Applies != OtAdditionalChargeCatalog.NoAplica,
            item.Origin,
            item.UpdatedAt,
            item.RowVersion);
}
