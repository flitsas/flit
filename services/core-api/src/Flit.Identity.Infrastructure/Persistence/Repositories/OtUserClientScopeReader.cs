using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// Lectura compartida del alcance de un usuario en un organismo: ÚNICA lectura de <c>ot_user_client_scopes</c> para el
/// resolver, <c>ConsolidadoLoteAccessChecker</c> y el hook de activación.
/// </summary>
internal static class OtUserClientScopeReader
{
    /// <returns><c>null</c> solo si no hay fila o el modo es <c>todos</c>. <c>especificos</c> = lista permitida (vacía si
    /// quedó huérfana: ve nada); <c>excepto_reservados</c> = todo menos lo reservado por OTROS usuarios; un modo que este
    /// código no entienda falla CERRADO (lista permitida vacía), nunca «sin restricción».</returns>
    public static async Task<OtClientRestriction?> ReadAsync(
        IOtClientScopeDb db, Guid userId, Guid transitOfficeId, CancellationToken cancellationToken)
    {
        var scope = await db.OtUserClientScopes
            .AsNoTracking()
            .Where(s => s.UserId == userId && s.TransitOfficeId == transitOfficeId)
            .Select(s => new { s.Id, s.Mode })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (scope is null || scope.Mode == OtUserClientScopeModes.Todos)
        {
            return null;
        }

        if (scope.Mode == OtUserClientScopeModes.ExceptoReservados)
        {
            var reserved = await OtClientReservations
                .ListReservedAsync(db, transitOfficeId, userId, cancellationToken).ConfigureAwait(false);
            return OtClientRestriction.ExceptReserved(reserved);
        }

        if (scope.Mode != OtUserClientScopeModes.Especificos)
        {
            return OtClientRestriction.Specific([]);
        }

        var ids = await db.OtUserClientScopeClients
            .AsNoTracking()
            .Where(c => c.ScopeId == scope.Id)
            .Select(c => c.ClientTenantId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return OtClientRestriction.Specific(ids);
    }
}
