namespace Flit.Admin.Domain.Companies.MandateSigners;

/// <summary>
/// HU #15270 — por qué el mandatario del organismo que ve la compañía NO es quien firma en ese organismo.
/// </summary>
/// <param name="Reason">Motivo por el que no puede firmar (código de la prelación); null si puede, pero firma otro.</param>
/// <param name="Status">«resolved», «selection_required», «none» o «not_applicable».</param>
/// <param name="SignerName">Quién firma hoy; null si no hay uno definido.</param>
/// <param name="IsFlit">Firma el Mandatario de FLIT.</param>
public sealed record OrganismSigningNotice(string? Reason, string Status, string? SignerName, bool IsFlit);

/// <summary>HU #15270 — consulta informativa, con la misma prelación del trámite.</summary>
public interface IOrganismMandateSignerSigningReader
{
    /// <summary>Solo trae los pares (mandatario, organismo) en los que firma alguien distinto o nadie.</summary>
    Task<IReadOnlyDictionary<(Guid SignerId, Guid TransitOfficeId), OrganismSigningNotice>> ReadAsync(
        Guid companyTenantId,
        IReadOnlyCollection<OrganismMandateSigner> signers,
        CancellationToken cancellationToken = default);
}
