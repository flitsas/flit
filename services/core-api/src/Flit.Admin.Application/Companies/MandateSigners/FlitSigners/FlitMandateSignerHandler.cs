using Flit.Admin.Domain.Companies.MandateSigners;

namespace Flit.Admin.Application.Companies.MandateSigners.FlitSigners;

/// <summary>Cuerpo de alta y edición. Los campos de modelo y firma solo se aceptan con el valor del Mandatario de FLIT.</summary>
public sealed record FlitMandateSignerRequest(
    string? FullName,
    string? DocumentType,
    string? DocumentNumber,
    string? Email,
    string? SignerModel = null,
    string? SignatureMethod = null,
    Guid? SignatureVaultId = null,
    string? ValidityKind = null,
    DateOnly? ValidFrom = null,
    DateOnly? ValidTo = null);

public enum FlitMandateSignerOutcome
{
    Ok,
    Invalid,
    Duplicate,
    NotFound,

    /// <summary>El ambiente no tiene la compañía Plataforma (tipo FLIT) activa.</summary>
    SinPlataforma,
}

public sealed record FlitMandateSignerResult(
    FlitMandateSignerOutcome Outcome,
    MandateSignerItem? Signer = null,
    IReadOnlyList<MandateSignerValidationError>? Errors = null);

/// <summary>
/// HU #15258 — alta, consulta, edición e inactivación del Mandatario de FLIT: una sola ficha por persona, sin
/// organismo, persona natural que firma con validación de identidad. El alta NO envía el enlace: la ficha nace
/// pendiente de validación. El control de Super Admin lo aplica la capa API.
/// </summary>
public sealed class FlitMandateSignerHandler(IMandateSignerReader reader, IFlitMandateSignerStore store, IFlitMandatoRefresh refresh)
{
    public const string SoloNaturalMessage = "El Mandatario de FLIT solo puede ser una persona natural.";

    public const string SoloBiometriaMessage =
        "El Mandatario de FLIT solo firma con validación de identidad; no usa el baúl de firmas.";

    public async Task<IReadOnlyList<MandateSignerItem>> ListAsync(CancellationToken cancellationToken = default)
    {
        var result = new List<MandateSignerItem>();
        foreach (var id in await store.ListIdsAsync(cancellationToken).ConfigureAwait(false))
        {
            if (await FindAsync(id, cancellationToken).ConfigureAwait(false) is { } signer)
            {
                result.Add(signer);
            }
        }

        return result;
    }

    public async Task<FlitMandateSignerResult> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var signer = await FindAsync(id, cancellationToken).ConfigureAwait(false);
        return signer is null
            ? new(FlitMandateSignerOutcome.NotFound)
            : new(FlitMandateSignerOutcome.Ok, signer);
    }

    public async Task<FlitMandateSignerResult> CreateAsync(
        FlitMandateSignerRequest request, Guid? actorId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var (profile, errors) = Evaluate(request, existing: null);
        if (errors.Count > 0)
        {
            return new(FlitMandateSignerOutcome.Invalid, Errors: errors);
        }

        var documentNumber = profile.DocumentNumber!;
        if (await store.ExistsByDocumentAsync(profile.DocumentType, documentNumber, null, cancellationToken)
                .ConfigureAwait(false))
        {
            return new(FlitMandateSignerOutcome.Duplicate);
        }

        if (await store.GetPlatformTenantIdAsync(cancellationToken).ConfigureAwait(false) is not { } tenantId)
        {
            return new(FlitMandateSignerOutcome.SinPlataforma);
        }

        var registeredAt = DateTimeOffset.UtcNow;
        try
        {
            var id = await store.CreateAsync(
                Data(tenantId, profile, request.Email!, registeredAt, actorId), cancellationToken)
                .ConfigureAwait(false);
            return await GetAsync(id, cancellationToken).ConfigureAwait(false);
        }
        catch (FlitMandateSignerDuplicateException)
        {
            return new(FlitMandateSignerOutcome.Duplicate);
        }
    }

    public async Task<FlitMandateSignerResult> UpdateAsync(
        Guid id, FlitMandateSignerRequest request, Guid? actorId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var existing = await FindAsync(id, cancellationToken).ConfigureAwait(false);
        if (existing is not { IsActive: true })
        {
            return new(FlitMandateSignerOutcome.NotFound);
        }

        var (profile, errors) = Evaluate(request, existing);
        if (errors.Count > 0)
        {
            return new(FlitMandateSignerOutcome.Invalid, Errors: errors);
        }

        if (await store.ExistsByDocumentAsync(profile.DocumentType, profile.DocumentNumber!, id, cancellationToken)
                .ConfigureAwait(false))
        {
            return new(FlitMandateSignerOutcome.Duplicate);
        }

        if (await store.GetPlatformTenantIdAsync(cancellationToken).ConfigureAwait(false) is not { } tenantId)
        {
            return new(FlitMandateSignerOutcome.SinPlataforma);
        }

        try
        {
            var updated = await store.UpdateAsync(
                    id, Data(tenantId, profile, request.Email!, existing.RegisteredAt, actorId), cancellationToken)
                .ConfigureAwait(false);
            return updated
                ? await GetAsync(id, cancellationToken).ConfigureAwait(false)
                : new(FlitMandateSignerOutcome.NotFound);
        }
        catch (FlitMandateSignerDuplicateException)
        {
            return new(FlitMandateSignerOutcome.Duplicate);
        }
    }

    public async Task<FlitMandateSignerResult> InactivateAsync(
        Guid id, Guid? actorId, CancellationToken cancellationToken = default)
    {
        if (await store.GetPlatformTenantIdAsync(cancellationToken).ConfigureAwait(false) is not { } tenantId)
        {
            return new(FlitMandateSignerOutcome.SinPlataforma);
        }

        var done = await store.InactivateAsync(id, tenantId, actorId, cancellationToken).ConfigureAwait(false);
        if (done)
        {
            await RefreshMandatesAsync(id, actorId, cancellationToken).ConfigureAwait(false);
        }

        return new(done ? FlitMandateSignerOutcome.Ok : FlitMandateSignerOutcome.NotFound);
    }

    public async Task<FlitMandateSignerResult> ReactivateAsync(
        Guid id, Guid? actorId, CancellationToken cancellationToken = default)
    {
        if (await store.GetPlatformTenantIdAsync(cancellationToken).ConfigureAwait(false) is not { } tenantId)
        {
            return new(FlitMandateSignerOutcome.SinPlataforma);
        }

        var done = await store.ReactivateAsync(id, tenantId, actorId, cancellationToken).ConfigureAwait(false);
        if (done)
        {
            await RefreshMandatesAsync(id, actorId, cancellationToken).ConfigureAwait(false);
        }

        return new(done ? FlitMandateSignerOutcome.Ok : FlitMandateSignerOutcome.NotFound);
    }

    private async Task RefreshMandatesAsync(Guid id, Guid? actorId, CancellationToken cancellationToken)
    {
        var companies = await store.ListCompanyNamesAsync(id, cancellationToken).ConfigureAwait(false);
        refresh.Request([.. companies.Select(c => c.CompanyTenantId)], actorId);
    }

    private async Task<MandateSignerItem?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        var signer = await reader.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        return signer is { IsFlit: true } ? signer : null;
    }

    private static SaveFlitMandateSignerData Data(
        Guid tenantId, MandateSignerProfile profile, string email, DateTimeOffset registeredAt, Guid? actorId) =>
        new(
            tenantId,
            profile.FullName,
            profile.DocumentType,
            profile.DocumentNumber!,
            email.Trim(),
            MandateSignerIntegrityHash.Compute(profile.FullName, profile.DocumentNumber, registeredAt),
            registeredAt,
            profile.ValidityKind,
            profile.ValidFrom,
            profile.ValidTo,
            actorId);

    private static (MandateSignerProfile Profile, List<MandateSignerValidationError> Errors) Evaluate(
        FlitMandateSignerRequest request, MandateSignerItem? existing)
    {
        var restrictions = new List<MandateSignerValidationError>();
        if (!IsOmittedOr(request.SignerModel, MandateSignerModels.Natural))
        {
            restrictions.Add(new("signerModel", SoloNaturalMessage, null));
        }

        if (!IsOmittedOr(request.SignatureMethod, MandateSignatureMethods.Biometria))
        {
            restrictions.Add(new("signatureMethod", SoloBiometriaMessage, null));
        }

        if (request.SignatureVaultId is { } vault && vault != Guid.Empty)
        {
            restrictions.Add(new("signatureVaultId", SoloBiometriaMessage, null));
        }

        var (profile, errors) = MandateSignerModelRules.Evaluate(
            new MandateSignerProfileInput(
                MandateSignerModels.Natural, MandateSignatureMethods.Biometria, request.ValidityKind,
                request.ValidFrom, request.ValidTo, request.FullName, request.DocumentType,
                request.DocumentNumber, request.Email, null),
            existing);
        errors.InsertRange(0, restrictions);

        Require(errors, "fullName", profile.FullName, 200, "Escribe el nombre del mandatario.");
        Require(errors, "documentNumber", profile.DocumentNumber, 50, "Escribe el número de documento.");
        Require(errors, "documentType", profile.DocumentType, 10, "Elige el tipo de documento.");
        if (request.Email?.Trim() is { Length: > 0 } email && (email.Length > 200 || !email.Contains('@', StringComparison.Ordinal)))
        {
            errors.Add(new("email", "Escribe un correo válido.", null));
        }

        return (profile, errors);
    }

    private static bool IsOmittedOr(string? value, string allowed) =>
        string.IsNullOrWhiteSpace(value) || string.Equals(value.Trim(), allowed, StringComparison.OrdinalIgnoreCase);

    private static void Require(
        List<MandateSignerValidationError> errors, string field, string? value, int maxLength, string message)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add(new(field, message, null));
        }
        else if (value.Length > maxLength)
        {
            errors.Add(new(field, $"Máximo {maxLength} caracteres.", null));
        }
    }
}
