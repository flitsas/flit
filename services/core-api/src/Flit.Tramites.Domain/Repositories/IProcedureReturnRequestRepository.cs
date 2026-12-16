using Flit.Tramites.Domain.ReturnRequests;

namespace Flit.Tramites.Domain.Repositories;

/// <summary>
/// HU #15121–#15123 — persistencia de <see cref="ProcedureReturnRequest"/>.
/// Una sola fila por <c>ProcedureInstanceId</c> (índice único en BD, gestionado por HU #15120).
/// </summary>
public interface IProcedureReturnRequestRepository
{
    /// <summary>
    /// Solicitud del trámite (cualquier estado), o <c>null</c> si nunca se ha solicitado.
    /// Como solo puede existir una fila por trámite, no hay ambigüedad.
    /// </summary>
    Task<ProcedureReturnRequest?> FindByProcedureInstanceIdAsync(
        Guid procedureInstanceId, CancellationToken ct = default);

    void Add(ProcedureReturnRequest request);

    void Update(ProcedureReturnRequest request);

    /// <summary>Persiste los cambios pendientes del repositorio.</summary>
    Task SaveChangesAsync(CancellationToken ct = default);
}
