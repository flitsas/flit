using Flit.Admin.Domain.Companies.MandateSigners;
using Flit.Admin.Domain.Identity;

namespace Flit.Admin.Application.Companies.MandateSigners.FlitSigners;

/// <summary>
/// Quién firma en un organismo. Sin identificadores, documento ni correo (Ley 1581).
/// </summary>
/// <param name="Status"><c>resolved</c> | <c>selection_required</c> | <c>none</c> | <c>not_applicable</c>.</param>
public sealed record FlitMandatarioViewSigner(string Status, string? FullName, bool IsFlit);

public sealed record FlitMandatarioViewOffice(
    Guid TransitOfficeId, string TransitOfficeName, string AssignmentMode, FlitMandatarioViewSigner Signer);

/// <param name="IdentityApproved">La validación está aprobada y vigente; si no, aún no firma.</param>
public sealed record FlitMandatarioView(
    string FullName,
    string? IdentityStatus,
    bool IdentityApproved,
    IReadOnlyList<FlitMandatarioViewOffice> Offices);

public sealed record FlitMandatarioCompanyView(FlitMandatarioView? Assignment);

public sealed record FlitMandatarioOfficeItem(
    Guid CompanyTenantId,
    string CompanyName,
    string FullName,
    string? IdentityStatus,
    bool IdentityApproved,
    string AssignmentMode,
    FlitMandatarioViewSigner Signer);

public sealed record FlitMandatarioOfficeView(IReadOnlyList<FlitMandatarioOfficeItem> Items);

/// <summary>
/// HU #15264 — vistas de solo lectura de la asignación del Mandatario de FLIT, para la compañía y para el organismo. El
/// firmante sale del resolver del trámite. El alcance (compañía propia / organismo del perfil) lo aplica la capa API.
/// </summary>
public sealed class GetFlitMandatarioViewHandler(
    IMandateSignerReader reader,
    IFlitMandatarioAssignmentStore store,
    IFlitMandatarioSigningReader signing)
{
    public async Task<FlitMandatarioCompanyView> ForCompanyAsync(
        Guid companyTenantId, CancellationToken cancellationToken = default)
    {
        var assignment = await store.FindActiveByCompanyAsync(companyTenantId, cancellationToken).ConfigureAwait(false);
        return new(assignment is null
            ? null
            : await BuildAsync(assignment, null, cancellationToken).ConfigureAwait(false));
    }

    public async Task<FlitMandatarioOfficeView> ForTransitOfficeAsync(
        Guid transitOfficeId, CancellationToken cancellationToken = default)
    {
        var items = new List<FlitMandatarioOfficeItem>();
        foreach (var assignment in await store.ListActiveAsync(cancellationToken).ConfigureAwait(false))
        {
            var view = await BuildAsync(assignment, transitOfficeId, cancellationToken).ConfigureAwait(false);
            // Sin el organismo en la lista efectiva de la compañía, el organismo no la atiende y no la ve.
            if (view is { Offices: [var office, ..] })
            {
                items.Add(new(
                    assignment.CompanyTenantId, assignment.CompanyName, view.FullName, view.IdentityStatus,
                    view.IdentityApproved, office.AssignmentMode, office.Signer));
            }
        }

        return new(items);
    }

    private async Task<FlitMandatarioView?> BuildAsync(
        FlitMandatarioAssignment assignment, Guid? transitOfficeId, CancellationToken cancellationToken)
    {
        var snapshot = await signing
            .ReadAsync(assignment.CompanyTenantId, [assignment.MandateSignerId], transitOfficeId, cancellationToken)
            .ConfigureAwait(false);
        if (transitOfficeId is not null && snapshot.Offices.Count == 0)
        {
            return null;
        }

        var signer = await reader.GetByIdAsync(assignment.MandateSignerId, cancellationToken).ConfigureAwait(false);
        var offices = snapshot.Offices
            .Select(o =>
            {
                var s = o.WithFlit.TryGetValue(assignment.MandateSignerId, out var withFlit) ? withFlit : o.Current;
                return new FlitMandatarioViewOffice(
                    o.TransitOfficeId, o.TransitOfficeName, o.AssignmentMode,
                    new(s.Status, s.FullName, s.IsFlit));
            })
            .ToList();

        return new(
            assignment.MandateSignerName, signer?.IdentityStatus,
            signer is { IsActive: true, IdentityStatus: AdminIdentityVigencia.Valid }, offices);
    }
}
