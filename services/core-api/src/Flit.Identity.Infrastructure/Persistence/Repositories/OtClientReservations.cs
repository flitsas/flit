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
        IOtClientScopeDb db, Guid transitOfficeId, Guid? excludeUserId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        return await Query(db, transitOfficeId, excludeUserId).Select(x => x.ClientTenantId).Distinct()
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Pares (usuario, cliente) de la misma definición de reserva, para mostrar «Reservado por» (HU #14965). Una sola consulta;
    /// <c>Name</c> es solo el nombre visible del usuario.
    /// </summary>
    public static async Task<IReadOnlyList<(Guid UserId, string Name, Guid ClientTenantId)>> ListReservationPairsAsync(
        IOtClientScopeDb db, Guid transitOfficeId, Guid? excludeUserId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        var rows = await Query(db, transitOfficeId, excludeUserId)
            .Select(x => new { x.UserId, x.DisplayName, x.ClientTenantId })
            .Distinct()
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => (r.UserId, r.DisplayName ?? string.Empty, r.ClientTenantId))];
    }

    private static IQueryable<ReservationRow> Query(IOtClientScopeDb db, Guid transitOfficeId, Guid? excludeUserId)
    {
        // La exclusión va ANTES de la proyección: filtrar sobre un tipo construido en la proyección no se traduce a SQL.
        var self = excludeUserId ?? Guid.Empty;
        var hasSelf = excludeUserId is not null;
        return
            from s in db.OtUserClientScopes.AsNoTracking()
            join c in db.OtUserClientScopeClients.AsNoTracking() on s.Id equals c.ScopeId
            join u in db.Users.AsNoTracking() on s.UserId equals u.Id
            where s.TransitOfficeId == transitOfficeId
                  && s.Mode == OtUserClientScopeModes.Especificos
                  && u.DeletedAt == null
                  && u.Status == "active"
                  && (!hasSelf || s.UserId != self)
            select new ReservationRow { UserId = s.UserId, DisplayName = u.DisplayName, ClientTenantId = c.ClientTenantId };
    }

    private sealed class ReservationRow
    {
        public Guid UserId { get; init; }

        public string? DisplayName { get; init; }

        public Guid ClientTenantId { get; init; }
    }
}
