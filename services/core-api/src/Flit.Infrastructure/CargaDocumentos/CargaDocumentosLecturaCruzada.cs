using Flit.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.CargaDocumentos;

/// <summary>
/// Épica #14676 — lectura sin RLS para el OT, que ve trámites de VARIAS compañías cliente a la vez. Mismo patrón que
/// <c>OtClientProcedureRepository</c> (<c>SET LOCAL row_security = off</c> dentro de una transacción). Solo se usa con ids
/// que la visibilidad ya resolvió para el principal, y toda consulta que la usa acota además por id Y por tenant.
/// </summary>
internal static class CargaDocumentosLecturaCruzada
{
    public static async Task<T> EjecutarAsync<T>(
        FlitDbContext db, bool cruzaTenants, Func<Task<T>> lectura, CancellationToken ct)
    {
        if (!cruzaTenants || !db.Database.IsRelational())
            return await lectura().ConfigureAwait(false);

        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                await db.Database.ExecuteSqlRawAsync("SET LOCAL row_security = off", ct).ConfigureAwait(false);
                var resultado = await lectura().ConfigureAwait(false);
                await transaction.CommitAsync(ct).ConfigureAwait(false);
                return resultado;
            }
        }).ConfigureAwait(false);
    }
}
