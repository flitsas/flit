using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Modules.Security.Domain.Auth;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// Al activarse la cuenta de un usuario invitado a un OT, SIEMPRE escribe su <c>admin.ot_user_client_scopes</c> (HU #14962: el
/// alcance es explícito, nunca queda en un estado indefinido) en el MISMO SaveChanges que el alta del usuario: o quedan los dos
/// o ninguno, así que no hay una ventana en la que el usuario exista sin restricción.
/// <list type="bullet">
/// <item>Compañías guardadas en la invitación (<c>admin.ot_invitation_client_scope_clients</c>) → <c>especificos</c> con esa lista.</item>
/// <item>Cabecera <c>admin.ot_invitation_client_scopes</c> con <c>excepto_reservados</c> → el usuario hereda ese modo, sin compañías.</item>
/// <item>Sin nada, un invitador restringido ('especificos') transmite su alcance actual; un invitador 'excepto_reservados'
/// transmite el modo; si no, <c>todos</c> explícito (lo que el usuario veía antes del cambio).</item>
/// </list>
/// Un tenant que no es OT no tiene alcance por compañías: no hace nada.
/// </summary>
public sealed class OtInvitationClientScopeActivationHook(IOtClientScopeDb db) : IUserActivationHook
{
    public async Task OnUserCreatedAsync(ActivationData data, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);

        var officeId = await db.TransitOfficeProfiles.AsNoTracking()
            .Where(p => p.TenantId == data.TenantId)
            .Select(p => (Guid?)p.TransitOfficeId)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (officeId is null)
        {
            // Un tenant que no es OT no tiene alcance por compañías que aplicar.
            return;
        }

        var clientIds = await db.OtInvitationClientScopeClients.AsNoTracking()
            .Where(c => c.InvitationId == data.InvitationId)
            .Select(c => c.ClientTenantId)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var mode = OtUserClientScopeModes.Todos;
        if (clientIds.Count > 0)
        {
            mode = OtUserClientScopeModes.Especificos;
        }
        else
        {
            var headerMode = await db.OtInvitationClientScopes.AsNoTracking()
                .Where(h => h.InvitationId == data.InvitationId)
                .Select(h => h.Mode)
                .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            if (headerMode == OtUserClientScopeModes.ExceptoReservados)
            {
                mode = OtUserClientScopeModes.ExceptoReservados;
            }
            else
            {
                // Red de seguridad: un invitador restringido no puede dejar a nadie en 'todos'. Si su invitación llegó sin
                // compañías ni cabecera (p. ej. falló guardarlas tras crearla), el invitado hereda el alcance ACTUAL del invitador.
                var inviterMode = await db.OtUserClientScopes.AsNoTracking()
                    .Where(s => s.UserId == data.InvitedBy && s.TransitOfficeId == officeId.Value)
                    .Select(s => s.Mode)
                    .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
                if (inviterMode == OtUserClientScopeModes.ExceptoReservados)
                {
                    mode = OtUserClientScopeModes.ExceptoReservados;
                }
                else if (inviterMode == OtUserClientScopeModes.Especificos)
                {
                    var inviterScope = await OtUserClientScopeReader
                        .ReadAsync(db, data.InvitedBy, officeId.Value, cancellationToken).ConfigureAwait(false);
                    if (inviterScope is { Ids.Count: > 0 })
                    {
                        clientIds = [.. inviterScope.Ids];
                        mode = OtUserClientScopeModes.Especificos;
                    }
                }
            }
        }

        var scopeId = Guid.CreateVersion7();
        db.OtUserClientScopes.Add(new OtUserClientScopeEntity
        {
            Id = scopeId,
            TenantId = data.TenantId,
            UserId = userId,
            TransitOfficeId = officeId.Value,
            Mode = mode,
            CreatedAt = data.ActivatedAt,
            CreatedBy = data.InvitedBy,
            UpdatedAt = data.ActivatedAt,
            UpdatedBy = data.InvitedBy,
            Clients =
            [
                .. (mode == OtUserClientScopeModes.Especificos ? clientIds : [])
                    .Select(id => new OtUserClientScopeClientEntity
                    {
                        ScopeId = scopeId,
                        ClientTenantId = id,
                        CreatedAt = data.ActivatedAt,
                        CreatedBy = data.InvitedBy,
                    }),
            ],
        });
    }
}
