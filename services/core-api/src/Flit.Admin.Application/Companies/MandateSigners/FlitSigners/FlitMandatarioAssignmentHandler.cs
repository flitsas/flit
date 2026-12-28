using System.Security.Cryptography;
using System.Text;
using Flit.Admin.Domain.Companies.MandateSigners;
using Flit.Admin.Domain.Identity;

namespace Flit.Admin.Application.Companies.MandateSigners.FlitSigners;

public enum FlitAssignmentOutcome
{
    Ok,
    SignerNotFound,
    CompanyNotFound,

    /// <summary>Se pidió quitar y la compañía no tiene asignado a ese mandatario (404).</summary>
    AssignmentNotFound,

    /// <summary>La vista previa ya no corresponde a lo que hay: no se aplica ningún cambio (409).</summary>
    StalePreview,
}

/// <param name="Operation"><c>assign</c> | <c>replace</c> | <c>remove</c> | <c>none</c> (ya estaba asignado).</param>
public sealed record FlitAssignmentPreview(
    Guid CompanyTenantId,
    string CompanyName,
    Guid MandateSignerId,
    string Operation,
    string? IdentityStatus,
    bool IdentityApproved,
    FlitAssignmentSignerRef? Replaces,
    string? Warning,
    IReadOnlyList<FlitAssignmentOfficePreview> Offices,
    string Fingerprint);

public sealed record FlitAssignmentSignerRef(Guid MandateSignerId, string FullName);

public sealed record FlitAssignmentOfficePreview(
    Guid TransitOfficeId,
    string TransitOfficeName,
    string AssignmentMode,
    bool Replaced,
    FlitPreviewSigner Current,
    FlitPreviewSigner Next);

public sealed record FlitAssignmentResult(FlitAssignmentOutcome Outcome, FlitAssignmentPreview? Preview = null);

/// <summary>
/// HU #15263 — vista previa, asignación, reemplazo y retiro de compañías del Mandatario de FLIT. Guardar exige la huella
/// de una vista previa que siga siendo cierta. El control de Super Admin lo aplica la capa API.
/// </summary>
public sealed class FlitMandatarioAssignmentHandler(
    IMandateSignerReader reader,
    IFlitMandatarioAssignmentStore store,
    IFlitMandatarioSigningReader signing)
{
    public const string AssignOperation = "assign";
    public const string ReplaceOperation = "replace";
    public const string RemoveOperation = "remove";
    public const string NoOperation = "none";

    public async Task<IReadOnlyList<FlitMandatarioAssignment>?> ListAsync(
        Guid mandateSignerId, CancellationToken cancellationToken = default)
    {
        var signer = await reader.GetByIdAsync(mandateSignerId, cancellationToken).ConfigureAwait(false);
        return signer is { IsFlit: true }
            ? await store.ListBySignerAsync(mandateSignerId, cancellationToken).ConfigureAwait(false)
            : null;
    }

    public async Task<FlitAssignmentResult> PreviewAsync(
        Guid mandateSignerId, Guid companyTenantId, bool remove, CancellationToken cancellationToken = default)
    {
        var (result, _) = await BuildAsync(mandateSignerId, companyTenantId, remove, cancellationToken)
            .ConfigureAwait(false);
        return result;
    }

    public async Task<FlitAssignmentResult> SaveAsync(
        Guid mandateSignerId,
        Guid companyTenantId,
        bool remove,
        string? previewFingerprint,
        Guid? actorId,
        CancellationToken cancellationToken = default)
    {
        var (result, currentSignerId) = await BuildAsync(mandateSignerId, companyTenantId, remove, cancellationToken)
            .ConfigureAwait(false);
        if (result.Preview is not { } preview)
        {
            return result;
        }

        if (!string.Equals(preview.Fingerprint, previewFingerprint?.Trim(), StringComparison.Ordinal))
        {
            return new(FlitAssignmentOutcome.StalePreview, preview);
        }

        if (preview.Operation == NoOperation)
        {
            return result;
        }

        var saved = await store
            .ReplaceAsync(companyTenantId, currentSignerId, remove ? null : mandateSignerId, actorId, cancellationToken)
            .ConfigureAwait(false);
        if (saved)
        {
            return result;
        }

        var (fresh, _) = await BuildAsync(mandateSignerId, companyTenantId, remove, cancellationToken)
            .ConfigureAwait(false);
        return new(FlitAssignmentOutcome.StalePreview, fresh.Preview);
    }

    private async Task<(FlitAssignmentResult Result, Guid? CurrentSignerId)> BuildAsync(
        Guid mandateSignerId, Guid companyTenantId, bool remove, CancellationToken cancellationToken)
    {
        var signer = await reader.GetByIdAsync(mandateSignerId, cancellationToken).ConfigureAwait(false);
        // Una ficha inactiva no se asigna, pero sus compañías sí se pueden quitar.
        if (signer is not { IsFlit: true } || (!remove && !signer.IsActive))
        {
            return (new(FlitAssignmentOutcome.SignerNotFound), null);
        }

        if (await store.FindCompanyAsync(companyTenantId, cancellationToken).ConfigureAwait(false) is not { } company)
        {
            return (new(FlitAssignmentOutcome.CompanyNotFound), null);
        }

        var current = await store.FindActiveByCompanyAsync(companyTenantId, cancellationToken).ConfigureAwait(false);
        if (remove && current?.MandateSignerId != mandateSignerId)
        {
            return (new(FlitAssignmentOutcome.AssignmentNotFound), null);
        }

        List<Guid> ids = current is null ? [mandateSignerId] : [mandateSignerId, current.MandateSignerId];
        var snapshot = await signing.ReadAsync(companyTenantId, [.. ids.Distinct()], cancellationToken)
            .ConfigureAwait(false);

        var operation = remove
            ? RemoveOperation
            : current is null ? AssignOperation
            : current.MandateSignerId == mandateSignerId ? NoOperation : ReplaceOperation;

        var offices = snapshot.Offices
            .Select(o =>
            {
                var today = Sign(o, current?.MandateSignerId, snapshot);
                var next = Sign(o, remove ? null : mandateSignerId, snapshot);
                return new FlitAssignmentOfficePreview(
                    o.TransitOfficeId, o.TransitOfficeName, o.AssignmentMode, o.Replaceable, today, next);
            })
            .ToList();

        var replaces = operation == ReplaceOperation
            ? new FlitAssignmentSignerRef(current!.MandateSignerId, current.MandateSignerName)
            : null;
        var warning = replaces is null
            ? null
            : $"Se cambiará a {replaces.FullName} por {signer.FullName} como Mandatario de FLIT de {company.Name}.";

        var fingerprint = Fingerprint(
            companyTenantId, signer, operation, current?.MandateSignerId, snapshot, offices);
        return (
            new(FlitAssignmentOutcome.Ok, new FlitAssignmentPreview(
                companyTenantId, company.Name, mandateSignerId, operation, signer.IdentityStatus,
                signer.IdentityStatus == AdminIdentityVigencia.Valid, replaces, warning, offices, fingerprint)),
            current?.MandateSignerId);
    }

    /// <summary>El Mandatario de FLIT firma solo si el mandato lleva persona y su validación está vigente.</summary>
    private static FlitPreviewSigner Sign(FlitOfficeSigning office, Guid? flitSignerId, FlitSigningSnapshot snapshot) =>
        office.Replaceable && flitSignerId is { } id && snapshot.SignableFlitSigners.TryGetValue(id, out var name)
            ? new(FlitPreviewSigner.Resolved, id, name, IsFlit: true)
            : office.Current;

    private static string Fingerprint(
        Guid companyTenantId,
        MandateSignerItem signer,
        string operation,
        Guid? currentSignerId,
        FlitSigningSnapshot snapshot,
        IReadOnlyList<FlitAssignmentOfficePreview> offices)
    {
        var text = new StringBuilder()
            .Append(companyTenantId).Append('|').Append(signer.Id).Append('|').Append(operation).Append('|')
            .Append(currentSignerId).Append('|').Append(signer.IdentityStatus);
        foreach (var o in offices.OrderBy(o => o.TransitOfficeId))
        {
            var trace = snapshot.Offices.First(x => x.TransitOfficeId == o.TransitOfficeId).ConfigurationTrace;
            text.Append('\n').Append(o.TransitOfficeId).Append('|').Append(o.AssignmentMode)
                .Append('|').Append(o.Current.Status).Append(o.Current.MandateSignerId)
                .Append('|').Append(o.Next.Status).Append(o.Next.MandateSignerId)
                .Append('|').Append(trace);
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }
}
