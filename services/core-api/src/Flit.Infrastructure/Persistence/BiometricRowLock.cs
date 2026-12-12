using Flit.Tramites.Application.Identity;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.Persistence;

/// <summary>
/// Bug #15020 — <see cref="IBiometricRowLock"/> sobre Postgres: transacción + <c>SELECT … FOR UPDATE</c> de la fila de la validación.
/// Cubre activación manual vs. recuperación de Kyverum (la tabla no tiene <c>row_version</c>).
/// </summary>
internal sealed class BiometricRowLock(FlitDbContext db) : IBiometricRowLock
{
    public async Task<T> RunLockedAsync<T>(Guid validationId, Func<CancellationToken, Task<T>> action, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(action);

        // Proveedores no relacionales (pruebas en memoria) o transacción ambiente ya abierta: sin estrategia propia.
        if (!db.Database.IsRelational() || db.Database.CurrentTransaction is not null)
        {
            if (db.Database.IsRelational())
                await BloquearFilaAsync(validationId, ct).ConfigureAwait(false);
            return await action(ct).ConfigureAwait(false);
        }

        var estrategia = db.Database.CreateExecutionStrategy();
        return await estrategia.ExecuteAsync(async () =>
        {
            // Cada intento parte de un contexto limpio: la acción vuelve a leer la fila ya bloqueada.
            db.ChangeTracker.Clear();
            var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await using (tx.ConfigureAwait(false))
            {
                await BloquearFilaAsync(validationId, ct).ConfigureAwait(false);
                var resultado = await action(ct).ConfigureAwait(false);
                await tx.CommitAsync(ct).ConfigureAwait(false);
                return resultado;
            }
        }).ConfigureAwait(false);
    }

    private Task<int> BloquearFilaAsync(Guid validationId, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM tramites.procedure_instance_biometric_validations WHERE id = {validationId} FOR UPDATE", ct);
}
