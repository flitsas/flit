using System.Security.Claims;

namespace Flit.Api.Endpoints;

/// <summary>
/// Actor de las escrituras del tarifario de compañía (Épica #15203). Sin un <c>sub</c> con formato
/// GUID no se sabe quién escribe, y la auditoría no podría decirlo: 401 y no se escribe.
/// </summary>
internal static class CotizacionActor
{
    public const string ErrorActorRequerido = "actor_requerido";

    public static bool TryResolve(ClaimsPrincipal user, out Guid actorId)
    {
        ArgumentNullException.ThrowIfNull(user);

        var raw = user.FindFirst("sub")?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(raw, out actorId) && actorId != Guid.Empty;
    }

    public static IResult Requerido() =>
        Results.Json(new { error = ErrorActorRequerido }, statusCode: StatusCodes.Status401Unauthorized);
}
