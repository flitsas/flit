using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.ReturnRequests;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// HU #15120–#15123 — persistencia de <see cref="ProcedureReturnRequest"/>.
/// <see cref="FindByProcedureInstanceIdAsync"/> sigue la entidad para que <see cref="Update"/> persista.
/// </summary>
internal sealed class ProcedureReturnRequestRepository(FlitDbContext db)
    : IProcedureReturnRequestRepository
{
    private const string UniquePerInstanceIndex = "uq_procedure_return_requests_per_instance";

    public Task<ProcedureReturnRequest?> FindByProcedureInstanceIdAsync(
        Guid procedureInstanceId, CancellationToken ct = default) =>
        db.ProcedureReturnRequests
            .Where(x => x.ProcedureInstanceId == procedureInstanceId)
            .SingleOrDefaultAsync(ct);

    public void Add(ProcedureReturnRequest request) => db.ProcedureReturnRequests.Add(request);

    public void Update(ProcedureReturnRequest request) => db.ProcedureReturnRequests.Update(request);

    public Task AddAsync(ProcedureReturnRequest request, CancellationToken ct = default)
    {
        db.ProcedureReturnRequests.Add(request);
        return SaveChangesAsync(ct);
    }

    public async Task SaveChangesAsync(CancellationToken ct = default)
    {
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (IsUniquePerInstanceViolation(ex))
        {
            throw new ReturnRequestAlreadyExistsException();
        }
    }

    private static bool IsUniquePerInstanceViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg
        && string.Equals(pg.ConstraintName, UniquePerInstanceIndex, StringComparison.Ordinal);
}
