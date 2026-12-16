using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.ReturnRequests;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// HU #15121–#15123 — persistencia de <see cref="ProcedureReturnRequest"/>.
/// Una sola fila por <c>ProcedureInstanceId</c> (garantizado por el índice único de BD de HU #15120).
/// </summary>
internal sealed class ProcedureReturnRequestRepository(FlitDbContext db) : IProcedureReturnRequestRepository
{
    public Task<ProcedureReturnRequest?> FindByProcedureInstanceIdAsync(
        Guid procedureInstanceId, CancellationToken ct = default) =>
        db.ProcedureReturnRequests
            .Where(x => x.ProcedureInstanceId == procedureInstanceId)
            .SingleOrDefaultAsync(ct);

    public void Add(ProcedureReturnRequest request) => db.ProcedureReturnRequests.Add(request);

    public void Update(ProcedureReturnRequest request) => db.ProcedureReturnRequests.Update(request);

    public Task SaveChangesAsync(CancellationToken ct = default) =>
        db.SaveChangesAsync(ct);
}
