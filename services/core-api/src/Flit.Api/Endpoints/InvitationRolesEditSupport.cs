using Flit.Modules.Security.Application.Auth.UpdateInvitationRoles;
using Flit.Modules.Security.Domain.Auth;

namespace Flit.Api.Endpoints;

/// <summary>Cuerpo de <c>PUT .../invitations/{id}/roles</c> (HU #14955).</summary>
/// <param name="RoleIds">Roles completos que debe tener la invitación (reemplazan a los anteriores). Al menos uno.</param>
public sealed record UpdateInvitationRolesRequest(Guid[]? RoleIds);

/// <summary>
/// HU #14955 — ejecuta <see cref="UpdateInvitationRolesHandler"/> y traduce sus errores a HTTP de forma idéntica en las tres
/// rutas (compañía, organismo de tránsito, hijas). Los cuerpos de error llevan <c>error</c> y <c>code</c> con el mismo valor.
/// </summary>
internal static class InvitationRolesEditSupport
{
    public static async Task<IResult> ExecuteAsync(
        UpdateInvitationRolesHandler handler,
        UpdateInvitationRolesCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await handler.HandleAsync(command, cancellationToken).ConfigureAwait(false);
            return Results.Ok(new { invitationId = result.InvitationId, roleIds = result.RoleIds });
        }
        catch (NoRolesSelectedException)
        {
            return Error(StatusCodes.Status400BadRequest, "NO_ROLES_SELECTED", "Debes seleccionar al menos un rol.");
        }
        catch (InvitationNotFoundException)
        {
            return Error(StatusCodes.Status404NotFound, "INVITATION_NOT_FOUND", "La invitación no existe o no pertenece a tu alcance.");
        }
        catch (InvitationNotPendingException)
        {
            return Error(
                StatusCodes.Status409Conflict,
                "INVITATION_NOT_PENDING",
                "La invitación ya no está pendiente (fue aceptada o cancelada), así que no se pueden cambiar sus roles.");
        }
        catch (InvitationRoleNotAllowedException ex)
        {
            return Error(StatusCodes.Status422UnprocessableEntity, ex.Reason, "Alguno de los roles seleccionados no se puede asignar en esta invitación.");
        }
        catch (Flit.Modules.Security.Domain.Auth.RoleNotFoundException)
        {
            return Error(StatusCodes.Status422UnprocessableEntity, "ROLE_NOT_FOUND", "Alguno de los roles seleccionados no existe o está inactivo.");
        }
    }

    public static IResult Error(int status, string code, string message) =>
        Results.Json(new { error = code, code, message }, statusCode: status);
}
