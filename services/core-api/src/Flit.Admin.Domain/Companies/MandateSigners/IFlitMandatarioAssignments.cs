namespace Flit.Admin.Domain.Companies.MandateSigners;

/// <summary>
/// HU #15263 — asignaciones compañía → Mandatario de FLIT (<c>admin.flit_mandatary_assignments</c>): a lo sumo una
/// activa por compañía. La asignación vale para todos los organismos de la compañía y no se hereda a sus hijas. No toca
/// los vínculos de los demás mandatarios.
/// </summary>
public interface IFlitMandatarioAssignmentStore
{
    /// <summary>Compañía activa que puede recibir la asignación (no la Plataforma). <c>null</c> si no existe.</summary>
    Task<FlitMandateSignerCompanyName?> FindCompanyAsync(Guid companyTenantId, CancellationToken cancellationToken = default);

    Task<FlitMandatarioAssignment?> FindActiveByCompanyAsync(
        Guid companyTenantId, CancellationToken cancellationToken = default);

    /// <summary>Asignaciones activas del mandatario, por nombre de compañía.</summary>
    Task<IReadOnlyList<FlitMandatarioAssignment>> ListBySignerAsync(
        Guid mandateSignerId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deja <paramref name="newSignerId"/> como asignado de la compañía (<c>null</c> = quitar), solo si el asignado
    /// actual sigue siendo <paramref name="expectedSignerId"/>, con su auditoría en la misma transacción.
    /// <c>false</c> = cambió entre tanto y no se guardó nada.
    /// </summary>
    /// <summary>Todas las asignaciones activas, por nombre de compañía.</summary>
    Task<IReadOnlyList<FlitMandatarioAssignment>> ListActiveAsync(CancellationToken cancellationToken = default);

    Task<bool> ReplaceAsync(
        Guid companyTenantId,
        Guid? expectedSignerId,
        Guid? newSignerId,
        Guid? actorId,
        CancellationToken cancellationToken = default);
}

public sealed record FlitMandatarioAssignment(
    Guid CompanyTenantId,
    string CompanyName,
    Guid MandateSignerId,
    string MandateSignerName,
    DateTimeOffset AssignedAt);

/// <summary>
/// HU #15263 — quién firma por organismo para una compañía, calculado con el resolver real del trámite: sin
/// Mandatario de FLIT y con cada uno de los consultados como asignado (HU #15264). Solo lectura.
/// </summary>
public interface IFlitMandatarioSigningReader
{
    Task<FlitSigningSnapshot> ReadAsync(
        Guid companyTenantId,
        IReadOnlyCollection<Guid> flitSignerIds,
        Guid? onlyTransitOfficeId = null,
        CancellationToken cancellationToken = default);
}

public sealed record FlitSigningSnapshot(IReadOnlyList<FlitOfficeSigning> Offices);

/// <param name="Replaceable"><c>false</c> en mandato institucional o abierto: no hay firmante persona.</param>
/// <param name="Current">Quién firma sin ningún Mandatario de FLIT.</param>
/// <param name="ConfigurationTrace">Huella de los candidatos y descartes del organismo, para detectar cambios.</param>
/// <param name="WithFlit">Quién firma con cada Mandatario de FLIT consultado como asignado; vacío si no aplica.</param>
public sealed record FlitOfficeSigning(
    Guid TransitOfficeId,
    string TransitOfficeName,
    string AssignmentMode,
    bool Replaceable,
    FlitPreviewSigner Current,
    string ConfigurationTrace,
    IReadOnlyDictionary<Guid, FlitPreviewSigner> WithFlit);

/// <param name="Status"><c>resolved</c> | <c>selection_required</c> | <c>none</c> | <c>not_applicable</c>.</param>
public sealed record FlitPreviewSigner(string Status, Guid? MandateSignerId, string? FullName, bool IsFlit)
{
    public const string Resolved = "resolved";
    public const string SelectionRequired = "selection_required";
    public const string None = "none";
    public const string NotApplicable = "not_applicable";
}

/// <summary>
/// HU #15263 — al cambiar quién representa a una compañía (asociar, quitar, activar o desactivar al Mandatario de
/// FLIT), los mandatos ya generados de sus trámites SIN entregar al organismo se vuelven a emitir en segundo plano.
/// </summary>
public interface IFlitMandatoRefresh
{
    void Request(IReadOnlyCollection<Guid> companyTenantIds, Guid? actorId);
}
