using Flit.Admin.Application.Plataforma.CompanyTariff;
using Flit.Admin.Domain.Plataforma.OtTariff;

namespace Flit.Admin.Application.Plataforma.OtTariff;

public sealed class ListOtTariffRowsHandler(IOtTariffRowRepository repository)
{
    public async Task<(OtTariffYearRowsResponse? List, string? Error, bool NotFound)> HandleAsync(
        Guid transitOfficeId,
        int year,
        CancellationToken cancellationToken = default)
    {
        var (office, error, notFound) = await OtTariffRowRules
            .ResolveScopeAsync(repository, transitOfficeId, year, cancellationToken).ConfigureAwait(false);
        if (office is not { } found)
            return (null, error, notFound);

        var tariffYear = (short)year;
        var flag = await repository
            .GetChargesTaxOrSemaforizacionAsync(transitOfficeId, tariffYear, cancellationToken)
            .ConfigureAwait(false);
        var items = await repository
            .ListCurrentRowsAsync(transitOfficeId, tariffYear, cancellationToken)
            .ConfigureAwait(false);
        return (new OtTariffYearRowsResponse(
            transitOfficeId,
            found.Name,
            found.Code,
            tariffYear,
            flag,
            items.Select(OtTariffRowRules.ToResponse).ToList()), null, false);
    }
}

public sealed class PatchOtTariffRowTotalHandler(IOtTariffRowRepository repository)
{
    public async Task<(OtTariffRowResponse? Row, string? Error, bool NotFound)> HandleAsync(
        Guid transitOfficeId,
        int year,
        Guid rowId,
        PatchOtTariffRowTotalRequest request,
        Guid actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        // El año se comprueba antes que el cuerpo; el organismo y el año existentes, después.
        if (!OtTariffRowRules.YearIsValid(year))
            return (null, OtTariffRowErrors.AnioInvalido, false);
        if (request.TotalCop is not { } total)
            return (null, OtTariffRowErrors.TotalObligatorio, false);
        if (!OtTariffRowRules.AmountIsValid(total))
            return (null, OtTariffRowErrors.TotalInvalido, false);
        if (request.RowVersion is not { } rowVersion)
            return (null, OtTariffRowErrors.RowVersionObligatorio, false);

        var (office, error, notFound) = await OtTariffRowRules
            .ResolveScopeAsync(repository, transitOfficeId, year, cancellationToken).ConfigureAwait(false);
        if (office is null)
            return (null, error, notFound);

        return await OtTariffRowRules.TranslateAsync(async () =>
            await repository
                .UpdateTotalAsync(transitOfficeId, (short)year, rowId, total, rowVersion, actorId, cancellationToken)
                .ConfigureAwait(false))
            .ConfigureAwait(false);
    }
}

public sealed class CreateOtTariffRowHandler(IOtTariffRowRepository repository)
{
    public async Task<(OtTariffRowResponse? Row, string? Error, bool NotFound)> HandleAsync(
        Guid transitOfficeId,
        int year,
        OtTariffRowRequest request,
        Guid actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var (office, scopeError, notFound) = await OtTariffRowRules
            .ResolveScopeAsync(repository, transitOfficeId, year, cancellationToken).ConfigureAwait(false);
        if (office is null)
            return (null, scopeError, notFound);

        var options = await repository.GetOptionsAsync(cancellationToken).ConfigureAwait(false);
        var (data, error) = OtTariffRowRules.Validate(request, options, stored: null);
        if (data is null)
            return (null, error, false);

        return await OtTariffRowRules.TranslateAsync(async () =>
            await repository.CreateAsync(transitOfficeId, (short)year, data, actorId, cancellationToken).ConfigureAwait(false))
            .ConfigureAwait(false);
    }
}

public sealed class UpdateOtTariffRowHandler(IOtTariffRowRepository repository)
{
    public async Task<(OtTariffRowResponse? Row, string? Error, bool NotFound)> HandleAsync(
        Guid transitOfficeId,
        int year,
        Guid rowId,
        OtTariffRowRequest request,
        Guid actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var (office, scopeError, notFound) = await OtTariffRowRules
            .ResolveScopeAsync(repository, transitOfficeId, year, cancellationToken).ConfigureAwait(false);
        if (office is null)
            return (null, scopeError, notFound);

        var stored = await repository
            .GetCurrentRowAsync(transitOfficeId, (short)year, rowId, cancellationToken).ConfigureAwait(false);
        if (stored is null)
            return (null, OtTariffRowErrors.FilaNoEncontrada, true);

        // Antes de validar: lo que se escribió sobre una versión vieja puede no ser válido para la actual.
        // Al guardar se vuelve a comparar con el candado tomado.
        if (request.RowVersion is { } seen && seen != stored.RowVersion)
            return (null, OtTariffRowErrors.ConflictoConcurrencia, false);

        var options = await repository.GetOptionsAsync(cancellationToken).ConfigureAwait(false);
        var (data, error) = OtTariffRowRules.Validate(request, options, stored);
        if (data is null)
            return (null, error, false);
        if (request.RowVersion is not { } rowVersion)
            return (null, OtTariffRowErrors.RowVersionObligatorio, false);

        return await OtTariffRowRules.TranslateAsync(async () =>
            await repository
                .UpdateAsync(transitOfficeId, (short)year, rowId, data, rowVersion, actorId, cancellationToken)
                .ConfigureAwait(false))
            .ConfigureAwait(false);
    }
}

public sealed class RetireOtTariffRowHandler(IOtTariffRowRepository repository)
{
    public async Task<(string? Error, bool NotFound)> HandleAsync(
        Guid transitOfficeId,
        int year,
        Guid rowId,
        long? rowVersion,
        Guid actorId,
        CancellationToken cancellationToken = default)
    {
        var (office, error, notFound) = await OtTariffRowRules
            .ResolveScopeAsync(repository, transitOfficeId, year, cancellationToken).ConfigureAwait(false);
        if (office is null)
            return (error, notFound);
        if (rowVersion is not { } version)
            return (OtTariffRowErrors.RowVersionObligatorio, false);

        var (_, failure, missing) = await OtTariffRowRules.TranslateAsync(async () =>
        {
            await repository
                .RetireAsync(transitOfficeId, (short)year, rowId, version, actorId, cancellationToken)
                .ConfigureAwait(false);
            return null;
        }).ConfigureAwait(false);
        return (failure, missing);
    }
}

public sealed class GetOtTariffOptionsHandler(IOtTariffRowRepository repository)
{
    public async Task<OtTariffOptionsResponse> HandleAsync(CancellationToken cancellationToken = default)
    {
        var options = await repository.GetOptionsAsync(cancellationToken).ConfigureAwait(false);
        return new OtTariffOptionsResponse(
            options.ProcedureCodes.Select(ToCode).ToList(),
            options.VehicleClasses,
            [
                .. options.ProcedureTypes.Select(ToCode),
                new(OtTariffTemplateCatalog.SinTipoActivo, OtTariffTemplateCatalog.SinTipoActivo),
                new(OtTariffTemplateCatalog.Variante, OtTariffTemplateCatalog.Variante),
            ]);
    }

    private static OtTariffCodeOption ToCode(OtTariffOption option) => new(option.Code, option.Name);
}

/// <summary>Reglas comunes de las filas del tarifario (contrato §2.2).</summary>
internal static class OtTariffRowRules
{
    public static bool YearIsValid(int year) =>
        year is >= CompanyTariffCalendar.MinYear and <= CompanyTariffCalendar.MaxYear;

    public static bool AmountIsValid(long? amount) => amount is null or (>= 0 and <= OtTariffTemplateCatalog.MaxAmountCop);

    public static async Task<((string Name, string? Code)? Office, string? Error, bool NotFound)> ResolveScopeAsync(
        IOtTariffRowRepository repository, Guid transitOfficeId, int year, CancellationToken cancellationToken)
    {
        if (!YearIsValid(year))
            return (null, OtTariffRowErrors.AnioInvalido, false);

        var office = await repository.GetTransitOfficeAsync(transitOfficeId, cancellationToken).ConfigureAwait(false);
        if (office is null)
            return (null, OtTariffRowErrors.OrganismoNoEncontrado, true);
        return await repository.YearExistsAsync((short)year, cancellationToken).ConfigureAwait(false)
            ? (office, null, false)
            : (null, OtTariffRowErrors.AnioNoEncontrado, true);
    }

    /// <summary>
    /// Limpia y valida lo escrito, y calcula SUMA y CONTROL. <paramref name="stored"/> es la fila que se
    /// edita; null al crear.
    /// </summary>
    public static (OtTariffRowDraft? Data, string? Error) Validate(
        OtTariffRowRequest request, OtTariffRowOptions options, OtTariffRowItem? stored)
    {
        var code = OtTariffText.Clean(request.TemplateProcedureCode);
        if (code.Length == 0)
            return (null, OtTariffRowErrors.CodigoTramiteObligatorio);
        var procedure = options.ProcedureCodes.FirstOrDefault(x => x.Code == code);
        if (procedure is null)
            return (null, OtTariffRowErrors.CodigoTramiteDesconocido);
        if (request.VehicleTariffClassId is not { } classId)
            return (null, OtTariffRowErrors.ClaseObligatoria);
        var vehicleClass = options.VehicleClasses.FirstOrDefault(x => x.Id == classId);
        if (vehicleClass is null)
            return (null, OtTariffRowErrors.ClaseDesconocida);

        var variant = OtTariffText.Clean(request.Variant);
        var name = OtTariffText.Clean(request.ProcedureName);
        var document = OtTariffText.Clean(request.DocumentName);
        var page = OtTariffText.Clean(request.SourcePage);
        var observation = OtTariffText.Clean(request.Observation);
        if (variant.Length > 120 || name.Length > 150 || document.Length > 200 || page.Length > 40 || observation.Length > 500)
            return (null, OtTariffRowErrors.TextoDemasiadoLargo);

        var (flitType, procedureTypeId, typeError) = ResolveFlitType(variant, request.FlitTypeRaw, options, stored);
        if (typeError is not null)
            return (null, typeError);

        var parsed = new OtTariffParsedRow
        {
            TemplateProcedureCode = code,
            ProcedureName = name.Length == 0 ? procedure.Name : name,
            Variant = variant,
            VehicleClassCode = vehicleClass.Code,
            DocumentName = NullIfEmpty(document),
            FlitTypeRaw = flitType,
            OrganismRightsCop = request.OrganismRightsCop,
            MinistryRightsCop = request.MinistryRightsCop,
            RuntRightsCop = request.RuntRightsCop,
            CuplCop = request.CuplCop,
            LicenseOrPlateCop = request.LicenseOrPlateCop,
            PlateSpeciesCop = request.PlateSpeciesCop,
            PlateIssueCop = request.PlateIssueCop,
            ProvisionalPermitCop = request.ProvisionalPermitCop,
            TaxiStickersCop = request.TaxiStickersCop,
            OperationCardCop = request.OperationCardCop,
            TotalCop = request.TotalCop,
            SourcePage = NullIfEmpty(page),
            Observation = NullIfEmpty(observation),
        };

        // Antes de sumar: con importes sin tope, la suma se desbordaría.
        if (!parsed.Concepts().All(AmountIsValid))
            return (null, OtTariffRowErrors.ConceptoInvalido);
        if (!AmountIsValid(parsed.TotalCop))
            return (null, OtTariffRowErrors.TotalInvalido);

        (parsed.ConceptsSumCop, parsed.ControlStatus) = OtTariffControl.Compute(parsed.Concepts(), parsed.TotalCop);
        return (
            new OtTariffRowDraft { Parsed = parsed, VehicleTariffClassId = classId, ProcedureTypeId = procedureTypeId },
            null);
    }

    /// <summary>
    /// Con variante siempre es VARIANTE. Un tipo que no está activo solo se admite si es el que la fila ya
    /// tenía: así se puede corregir otro dato de una fila importada sin tener que cambiarle el tipo.
    /// </summary>
    private static (string FlitType, Guid? ProcedureTypeId, string? Error) ResolveFlitType(
        string variant, string? requested, OtTariffRowOptions options, OtTariffRowItem? stored)
    {
        if (variant.Length > 0)
            return (OtTariffTemplateCatalog.Variante, null, null);

        var flitType = OtTariffText.Clean(requested);
        if (flitType.Length == 0)
            return (flitType, null, OtTariffRowErrors.TipoFlitObligatorio);
        if (flitType == OtTariffTemplateCatalog.SinTipoActivo)
            return (flitType, null, null);
        if (flitType == OtTariffTemplateCatalog.Variante)
            return (flitType, null, OtTariffRowErrors.TipoFlitInvalido);
        if (options.ProcedureTypes.FirstOrDefault(x => x.Code == flitType) is { } active)
            return (flitType, active.Id, null);
        return stored?.FlitTypeRaw == flitType
            ? (flitType, stored.ProcedureTypeId, null)
            : (flitType, null, OtTariffRowErrors.TipoFlitInvalido);
    }

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;

    public static async Task<(OtTariffRowResponse? Row, string? Error, bool NotFound)> TranslateAsync(
        Func<Task<OtTariffRowItem?>> write)
    {
        try
        {
            var saved = await write().ConfigureAwait(false);
            return (saved is null ? null : ToResponse(saved), null, false);
        }
        catch (OtTariffRowNotFoundException)
        {
            return (null, OtTariffRowErrors.FilaNoEncontrada, true);
        }
        catch (OtTariffRowConcurrencyException)
        {
            return (null, OtTariffRowErrors.ConflictoConcurrencia, false);
        }
        catch (OtTariffRowDuplicateException)
        {
            return (null, OtTariffRowErrors.GranoDuplicado, false);
        }
        catch (OtTariffRowTypeDuplicateException)
        {
            return (null, OtTariffRowErrors.TipoFlitDuplicado, false);
        }
        catch (OtTariffRowLimitException)
        {
            return (null, OtTariffRowErrors.LimiteFilas, false);
        }
    }

    public static OtTariffRowResponse ToResponse(OtTariffRowItem item) =>
        new(
            item.Id,
            item.TransitOfficeId,
            item.Year,
            item.TemplateProcedureCode,
            item.ProcedureName,
            item.Variant,
            item.VehicleTariffClassId,
            item.VehicleClassCode,
            item.DocumentName,
            item.FlitTypeRaw,
            item.ProcedureTypeId,
            item.OrganismRightsCop,
            item.MinistryRightsCop,
            item.RuntRightsCop,
            item.CuplCop,
            item.LicenseOrPlateCop,
            item.PlateSpeciesCop,
            item.PlateIssueCop,
            item.ProvisionalPermitCop,
            item.TaxiStickersCop,
            item.OperationCardCop,
            item.TotalCop,
            item.ConceptsSumCop,
            item.ControlStatus,
            item.SourcePage,
            item.Observation,
            item.Origin,
            item.IsQuotable,
            item.FlitTypeRecognized,
            item.UpdatedAt,
            item.RowVersion);
}

/// <summary>
/// Lookup interno para el motor F4a (HU #15294). No cotiza; solo resuelve la fila base.
/// </summary>
public sealed class OtTariffQuoteLookup(IOtTariffRowRepository repository) : IOtTariffQuoteLookup
{
    public Task<OtTariffQuoteMatch?> FindQuotableAsync(
        Guid transitOfficeId,
        short year,
        Guid procedureTypeId,
        Guid vehicleTariffClassId,
        CancellationToken cancellationToken = default) =>
        repository.FindQuotableAsync(
            transitOfficeId,
            year,
            procedureTypeId,
            vehicleTariffClassId,
            cancellationToken);
}
