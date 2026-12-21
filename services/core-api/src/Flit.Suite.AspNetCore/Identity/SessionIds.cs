using System.Globalization;
using System.Security.Claims;

namespace Flit.Api.Identity;

/// <summary>
/// Identificador de la sesión para el latido y el cierre por inactividad (Épica #14492).
/// En OIDC es <c>oi_au_id</c>. En la sesión legacy (JWT de 12 h, sin ese claim) es <c>sub</c> + <c>iat</c>:
/// las pestañas del mismo login comparten el reloj y otro inicio de sesión no.
/// </summary>
public static class SessionIds
{
    public const string OidcClaim = "oi_au_id";
    public const int MaxLength = 128;

    public static string? FromPrincipal(ClaimsPrincipal? user)
    {
        if (user is null)
            return null;

        var oidc = user.FindFirst(OidcClaim)?.Value;
        if (!string.IsNullOrWhiteSpace(oidc) && oidc.Length <= MaxLength)
            return oidc;

        var sub = user.FindFirst("sub")?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrWhiteSpace(sub) || !IssuedAtSeconds(user, out var iat))
            return null;

        var sid = string.Concat("legacy:", sub, ":", iat.ToString(CultureInfo.InvariantCulture));
        return sid.Length <= MaxLength ? sid : null;
    }

    public static DateTimeOffset? IssuedAt(ClaimsPrincipal? user) =>
        IssuedAtSeconds(user, out var iat) ? DateTimeOffset.FromUnixTimeSeconds(iat) : null;

    public static bool IssuedAtSeconds(ClaimsPrincipal? user, out long iat)
    {
        iat = 0;
        return long.TryParse(user?.FindFirst("iat")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out iat);
    }
}
