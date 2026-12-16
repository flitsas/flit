using Flit.Tramites.Domain.ReturnRequests;

namespace Flit.Tramites.Domain.Repositories;

/// <summary>
/// HU #15120 — persistencia mínima de <see cref="ProcedureReturnRequest"/>: consultar si ya existe
/// una solicitud de devolución para un trámite y crear la fila. El aislamiento de tenant se realiza
/// en BD vía RLS (<c>tenant_isolation</c> policy en <c>tramites.procedure_return_requests</c>);
/// la implementación no filtra explícitamente por <c>tenant_id</c> porque la unicidad real
/// es por <c>procedure_instance_id</c> global (un trámite pertenece a un solo tenant).
/// </summary>
public interface IProcedureReturnRequestRepository
{
    /// <summary>
    /// Solicitud de devolución del trámite (cualquier estado), o <c>null</c> si no existe ninguna.
    /// A lo sumo puede haber una, por el índice único <c>uq_procedure_return_requests_per_instance</c>.
    /// Usada por la gate de creación para rechazar duplicados (AC2/AC3).
    /// </summary>
    Task<ProcedureReturnRequest?> FindByProcedureInstanceIdAsync(
        Guid procedureInstanceId, CancellationToken ct = default);

    /// <summary>
    /// Persiste la nueva solicitud. Traduce el <c>23505</c> del índice único
    /// <c>uq_procedure_return_requests_per_instance</c> a
    /// <see cref="ReturnRequestAlreadyExistsException"/> (AC2/AC3, checklist §B12: no reimplementar
    /// la unicidad en memoria, la BD es la fuente de verdad ante una carrera concurrente).
    /// </summary>
    Task AddAsync(ProcedureReturnRequest request, CancellationToken ct = default);
}
