using Flit.Admin.Domain.Companies.MandateSigners;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// HU #15268 — lectura de <see cref="IOrganismMandateSignerReader"/>. Corre con RLS apagado
/// (<see cref="CrossTenantRead"/>), así que las dos fuentes (asignación y asociación) van filtradas por la compañía
/// consultada y solo se proyectan id, nombre y organismo.
/// </summary>
internal sealed class DbOrganismMandateSignerReader(FlitDbContext context) : IOrganismMandateSignerReader
{
    private readonly FlitDbContext _context = context ?? throw new ArgumentNullException(nameof(context));

    public Task<IReadOnlyList<OrganismMandateSigner>> ListForCompanyAsync(
        Guid companyTenantId,
        CancellationToken cancellationToken = default) =>
        CrossTenantRead.ExecuteAsync(
            _context,
            () => ReadAsync(companyTenantId, cancellationToken),
            cancellationToken);

    private async Task<IReadOnlyList<OrganismMandateSigner>> ReadAsync(
        Guid companyTenantId,
        CancellationToken cancellationToken)
    {
        // Asignado: el que el organismo fijó para esta compañía en la regla compañía×OT.
        var assigned = await _context.CompanyOtMandateRules
            .AsNoTracking()
            .Where(r => r.CompanyTenantId == companyTenantId && r.DefaultMandateSignerId != null)
            .Select(r => new { SignerId = r.DefaultMandateSignerId!.Value, r.TransitOfficeId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var associated = await _context.MandateSignerAssociatedCompanies
            .AsNoTracking()
            .Where(a => a.AssociatedCompanyTenantId == companyTenantId && a.IsActive)
            .Select(a => new { SignerId = a.MandateSignerId, a.TransitOfficeId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var pairs = assigned.Concat(associated).Distinct().ToList();
        if (pairs.Count == 0)
        {
            return [];
        }

        var signerIds = pairs.Select(p => p.SignerId).Distinct().ToList();

        // Del organismo = sin compañía propietaria (mismo criterio con el que el OT puede asignarlo). El de otra
        // compañía no se revela aunque la haya asociado.
        var signers = await _context.MandateSigners
            .AsNoTracking()
            .Where(s => signerIds.Contains(s.Id)
                && s.IsActive
                && s.DeletedAt == null
                // HU #15263 — el Mandatario de FLIT tampoco tiene compañía propietaria, pero no es del organismo.
                && !s.IsFlit
                && !_context.MandateSignerCompanies.Any(c => c.MandateSignerId == s.Id && c.IsActive))
            .Select(s => new { s.Id, s.FullName, s.TransitOfficeId })
            .ToDictionaryAsync(s => s.Id, cancellationToken)
            .ConfigureAwait(false);

        if (signers.Count == 0)
        {
            return [];
        }

        var bridge = (await _context.MandateSignerTransitOffices
                .AsNoTracking()
                .Where(o => signerIds.Contains(o.MandateSignerId) && o.IsActive)
                .Select(o => new { SignerId = o.MandateSignerId, o.TransitOfficeId })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .ToHashSet();

        // HU #15269 — el que tuvo vínculo propietario en ese organismo (aunque esté retirado) no es del organismo:
        // mismo criterio con el que el directorio decide quién firma.
        var formerlyOwned = (await _context.MandateSignerCompanies
                .AsNoTracking()
                .Where(c => signerIds.Contains(c.MandateSignerId))
                .Select(c => new { SignerId = c.MandateSignerId, c.TransitOfficeId })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .ToHashSet();

        var officeIds = pairs.Select(p => p.TransitOfficeId).Distinct().ToList();
        var officeNames = await _context.TransitOffices
            .AsNoTracking()
            .Where(o => officeIds.Contains(o.Id) && o.IsActive)
            .Select(o => new { o.Id, o.Name })
            .ToDictionaryAsync(o => o.Id, o => o.Name, cancellationToken)
            .ConfigureAwait(false);

        return
        [
            .. pairs
                .Where(p => signers.TryGetValue(p.SignerId, out var s)
                    && officeNames.ContainsKey(p.TransitOfficeId)
                    && !formerlyOwned.Contains(new { p.SignerId, p.TransitOfficeId })
                    && (s.TransitOfficeId == p.TransitOfficeId
                        || bridge.Contains(new { p.SignerId, p.TransitOfficeId })))
                .Select(p => new OrganismMandateSigner(
                    p.SignerId, p.TransitOfficeId, officeNames[p.TransitOfficeId], signers[p.SignerId].FullName))
                .OrderBy(x => x.TransitOfficeName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.FullName, StringComparer.OrdinalIgnoreCase),
        ];
    }
}
