using Flit.Tramites.Domain.ReturnRequests;

namespace Flit.Tramites.Domain.Repositories;

/// <summary>
/// HU #15120–#15123 — persistencia de <see cref="ProcedureReturnRequest"/>.
/// Una sola fila por trámite. El aislamiento de tenant está en la política RLS de la tabla.
/// </summary>
public interface IProcedureReturnRequestRepository
{
    /// <summary>
    /// Solicitud del trámite (cualquier estado), con seguimiento para poder actualizarla, o <c>null</c>.
    /// </summary>
    Task<ProcedureReturnRequest?> FindByProcedureInstanceIdAsync(
        Guid procedureInstanceId, CancellationToken ct = default);

    void Add(ProcedureReturnRequest request);

    void Update(ProcedureReturnRequest request);

    Task SaveChangesAsync(CancellationToken ct = default);

    /// <summary>
    /// Inserta y persiste. El <c>23505</c> del índice único se traduce a
    /// <see cref="ReturnRequestAlreadyExistsException"/>.
    /// </summary>
    Task AddAsync(ProcedureReturnRequest request, CancellationToken ct = default);
}
