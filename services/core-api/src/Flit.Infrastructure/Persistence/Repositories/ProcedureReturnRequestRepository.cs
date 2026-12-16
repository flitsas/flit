using Flit.Tramites.Domain.ReturnRequests;
using Flit.Tramites.Domain.Repositories;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// HU #15120 — persistencia de <see cref="ProcedureReturnRequest"/>. El aislamiento de tenant está
/// en la RLS de la tabla (<c>tenant_isolation</c> policy); no se filtra explícitamente por
/// <c>tenant_id</c> en las consultas porque la unicidad real es por <c>procedure_instance_id</c>
/// global (mismo criterio con el que se define el índice único en BD).
/// </summary>
internal sealed class ProcedureReturnRequestRepository(FlitDbContext db)
    : IProcedureReturnRequestRepository
{
    private const string UniquePerInstanceIndex = "uq_procedure_return_requests_per_instance";

    /// <inheritdoc />
    public Task<ProcedureReturnRequest?> FindByProcedureInstanceIdAsync(
        Guid procedureInstanceId, CancellationToken ct = default) =>
        db.ProcedureReturnRequests
            .AsNoTracking()
            .Where(x => x.ProcedureInstanceId == procedureInstanceId)
            .SingleOrDefaultAsync(ct);

    /// <inheritdoc />
    public async Task AddAsync(ProcedureReturnRequest request, CancellationToken ct = default)
    {
        db.ProcedureReturnRequests.Add(request);
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (IsUniquePerInstanceViolation(ex))
        {
            // AC2/AC3 — carrera concurrente: dos solicitudes simultáneas para el mismo trámite.
            // La gate en memoria ya cubrió el caso normal; esto cierra la condición de carrera.
            // Se traduce el 23505 a excepción de dominio (checklist §B12).
            throw new ReturnRequestAlreadyExistsException();
        }
    }

    private static bool IsUniquePerInstanceViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg
        && string.Equals(pg.ConstraintName, UniquePerInstanceIndex, StringComparison.Ordinal);
}
