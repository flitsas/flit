using Flit.Admin.Domain.Companies.MandateSigners;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Documents;
using Flit.Tramites.Domain.Integration;

namespace Flit.Infrastructure.OtRules;

/// <summary>
/// HU #15270 — <see cref="IOrganismMandateSignerSigningReader"/> sobre el mismo directorio y prelación del trámite.
/// </summary>
internal sealed class OrganismMandateSignerSigningReader(
    FlitDbContext context,
    IMandateRequirementPolicy policy,
    IMandateSignerDirectory directory,
    ISignatureVaultPolicy vaultPolicy) : IOrganismMandateSignerSigningReader
{
    public Task<IReadOnlyDictionary<(Guid SignerId, Guid TransitOfficeId), OrganismSigningNotice>> ReadAsync(
        Guid companyTenantId,
        IReadOnlyCollection<OrganismMandateSigner> signers,
        CancellationToken cancellationToken = default) =>
        CrossTenantRead.ExecuteAsync(
            context,
            () => ReadCoreAsync(companyTenantId, signers, cancellationToken),
            cancellationToken);

    private async Task<IReadOnlyDictionary<(Guid SignerId, Guid TransitOfficeId), OrganismSigningNotice>> ReadCoreAsync(
        Guid companyTenantId,
        IReadOnlyCollection<OrganismMandateSigner> signers,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<(Guid SignerId, Guid TransitOfficeId), OrganismSigningNotice>();
        if (signers.Count == 0)
        {
            return result;
        }

        var flit = await directory.GetFlitAssignedAsync(companyTenantId, cancellationToken).ConfigureAwait(false);
        foreach (var office in signers.GroupBy(s => s.TransitOfficeId))
        {
            var config = await policy.ResolveByOfficeIdAsync(office.Key, companyTenantId, cancellationToken)
                .ConfigureAwait(false);
            if (MandatoAssignmentModeCodes.SkipsPersonSigner(config?.AssignmentMode))
            {
                foreach (var s in office)
                {
                    result[(s.Id, office.Key)] = new(null, "not_applicable", null, IsFlit: false);
                }

                continue;
            }

            // Sin FLIT: de ahí sale por qué el del organismo no puede firmar (con FLIT no se evalúa a nadie más).
            var (resolution, prelacion) = await MandateSignerPreviewResolver
                .ResolveAsync(
                    directory, vaultPolicy, office.Key, companyTenantId, config, mandatarioFlit: null,
                    cancellationToken)
                .ConfigureAwait(false);
            var level = prelacion.Level;
            if (flit is not null)
            {
                var (withFlit, withFlitPrelacion) = await MandateSignerPreviewResolver
                    .ResolveAsync(
                        directory, vaultPolicy, office.Key, companyTenantId, config, flit, cancellationToken)
                    .ConfigureAwait(false);
                (resolution, level) = (withFlit, withFlitPrelacion.Level);
            }

            foreach (var s in office)
            {
                var resolved = resolution.Status == MandateSignerResolutionStatus.Resolved;
                if (resolved && resolution.Signer!.Id == s.Id)
                {
                    continue;
                }

                var reason = prelacion.Descartados.FirstOrDefault(d => d.SignerId == s.Id)?.Motivo;
                var status = resolution.Status switch
                {
                    MandateSignerResolutionStatus.Resolved => "resolved",
                    MandateSignerResolutionStatus.RequiereSeleccion => "selection_required",
                    _ => "none",
                };
                result[(s.Id, office.Key)] = new(
                    reason,
                    status,
                    resolved ? resolution.Signer!.Nombre : null,
                    resolved && level == MandateSignerLevel.MandatarioFlit);
            }
        }

        return result;
    }
}
