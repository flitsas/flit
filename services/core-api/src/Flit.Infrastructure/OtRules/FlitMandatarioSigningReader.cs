using Flit.Admin.Domain.Companies.MandateSigners;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Documents;
using Flit.Tramites.Domain.Integration;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.OtRules;

/// <summary>
/// HU #15263 — <see cref="IFlitMandatarioSigningReader"/> con la MISMA configuración, directorio y prelación del
/// trámite. Los organismos son los de la lista efectiva de la compañía.
/// </summary>
internal sealed class FlitMandatarioSigningReader(
    FlitDbContext context,
    IEffectiveTransitOfficeListResolver offices,
    IMandateRequirementPolicy policy,
    IMandateSignerDirectory directory,
    ISignatureVaultPolicy vaultPolicy) : IFlitMandatarioSigningReader
{
    public Task<FlitSigningSnapshot> ReadAsync(
        Guid companyTenantId,
        IReadOnlyCollection<Guid> flitSignerIds,
        Guid? onlyTransitOfficeId = null,
        CancellationToken cancellationToken = default) =>
        CrossTenantRead.ExecuteAsync(
            context,
            () => ReadCoreAsync(companyTenantId, flitSignerIds, onlyTransitOfficeId, cancellationToken),
            cancellationToken);

    private async Task<FlitSigningSnapshot> ReadCoreAsync(
        Guid companyTenantId,
        IReadOnlyCollection<Guid> flitSignerIds,
        Guid? onlyTransitOfficeId,
        CancellationToken cancellationToken)
    {
        var officeIds = (await offices.ListEffectiveOfficeIdsAsync(companyTenantId, cancellationToken)
            .ConfigureAwait(false))
            .Where(id => onlyTransitOfficeId is null || id == onlyTransitOfficeId)
            .ToList();
        var catalog = await context.TransitOffices.AsNoTracking()
            .Where(o => officeIds.Contains(o.Id) && o.IsActive)
            .OrderBy(o => o.Name)
            .Select(o => new { o.Id, o.Name })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var flits = new List<MandateSignerCandidate>(flitSignerIds.Count);
        foreach (var id in flitSignerIds)
        {
            if (await directory.GetByIdAsync(id, cancellationToken).ConfigureAwait(false) is { } flit)
            {
                flits.Add(flit);
            }
        }

        var result = new List<FlitOfficeSigning>(catalog.Count);
        foreach (var office in catalog)
        {
            var config = await policy.ResolveByOfficeIdAsync(office.Id, companyTenantId, cancellationToken)
                .ConfigureAwait(false);
            var mode = MandatoAssignmentModeCodes.Resolve(config?.AssignmentMode);
            if (MandatoAssignmentModeCodes.SkipsPersonSigner(config?.AssignmentMode))
            {
                result.Add(new(
                    office.Id, office.Name, mode, Replaceable: false,
                    new(FlitPreviewSigner.NotApplicable, null, config!.InstitutionalMandataryName, IsFlit: false),
                    config.InstitutionalMandataryNit ?? string.Empty,
                    new Dictionary<Guid, FlitPreviewSigner>()));
                continue;
            }

            var (resolution, prelacion) = await MandateSignerPreviewResolver
                .ResolveAsync(
                    directory, vaultPolicy, office.Id, companyTenantId, config, mandatarioFlit: null, cancellationToken)
                .ConfigureAwait(false);
            var current = Describe(resolution, prelacion);
            var trace = string.Join(
                ',',
                prelacion.Validos.Select(c => c.Id.ToString())
                    .Concat(prelacion.Descartados.Select(d => $"{d.SignerId}:{d.Motivo}"))
                    .Order(StringComparer.Ordinal));
            var withFlit = new Dictionary<Guid, FlitPreviewSigner>();
            foreach (var flit in flits)
            {
                var (flitResolution, flitPrelacion) = await MandateSignerPreviewResolver
                    .ResolveAsync(
                        directory, vaultPolicy, office.Id, companyTenantId, config, flit, cancellationToken)
                    .ConfigureAwait(false);
                withFlit[flit.Id] = Describe(flitResolution, flitPrelacion);
            }

            result.Add(new(office.Id, office.Name, mode, Replaceable: true, current, trace, withFlit));
        }

        return new(result);
    }

    private static FlitPreviewSigner Describe(MandateSignerResolution resolution, MandateSignerPrelacion prelacion) =>
        resolution.Status switch
        {
            MandateSignerResolutionStatus.Resolved => new(
                FlitPreviewSigner.Resolved, resolution.Signer!.Id, resolution.Signer.Nombre,
                IsFlit: prelacion.Level == MandateSignerLevel.MandatarioFlit),
            MandateSignerResolutionStatus.RequiereSeleccion => new(
                FlitPreviewSigner.SelectionRequired, null, null, IsFlit: false),
            _ => new(FlitPreviewSigner.None, null, null, IsFlit: false),
        };
}
