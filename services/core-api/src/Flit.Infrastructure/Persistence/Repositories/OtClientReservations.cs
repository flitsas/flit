using Flit.Infrastructure.Persistence.Entities.Admin;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// Única definición de «cliente reservado» (ADR-0099): una compañía cliente está reservada en un organismo cuando algún
/// usuario con alcance <c>especificos</c> en ese organismo la tiene asignada, el usuario está activo
/// (<c>status = 'active'</c>) y no eliminado (<c>deleted_at IS NULL</c>). Varios designados por cliente: basta uno.
/// No se filtra por suspensión de producto (HU #14587): suspender no libera la reserva. Una invitación pendiente no reserva
/// porque su alcance solo pasa a <c>ot_user_client_scopes</c> al activarse la cuenta. Sin caché entre peticiones: el efecto
/// de reservar, desactivar o eliminar es inmediato.
/// <para>Sin RLS en las tablas de alcance ni en <c>identity.users</c>: no requiere <c>row_security = off</c>. Una sola
/// consulta <c>SELECT DISTINCT</c> apoyada en <c>ix_ot_user_client_scopes_office_especificos</c> (DDL 216).</para>
/// </summary>
internal static class OtClientReservations
{
    /// <summary>Compañías reservadas por OTROS usuarios (excluye al <paramref name="excludeUserId"/>).</summary>
    public static async Task<IReadOnlyList<Guid>> ListReservedAsync(
        FlitDbContext db, Guid transitOfficeId, Guid? excludeUserId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        var query =
            from s in db.OtUserClientScopes.AsNoTracking()
            join c in db.OtUserClientScopeClients.AsNoTracking() on s.Id equals c.ScopeId
            join u in db.Users.AsNoTracking() on s.UserId equals u.Id
            where s.TransitOfficeId == transitOfficeId
                  && s.Mode == OtUserClientScopeModes.Especificos
                  && u.DeletedAt == null
                  && u.Status == "active"
            select new { s.UserId, c.ClientTenantId };

        if (excludeUserId is Guid self)
        {
            query = query.Where(x => x.UserId != self);
        }

        return await query.Select(x => x.ClientTenantId).Distinct()
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }
}
