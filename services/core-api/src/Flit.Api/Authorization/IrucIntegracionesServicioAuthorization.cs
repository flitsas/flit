using System.Security.Claims;
using Flit.Api.Identity;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;

namespace Flit.Api.Authorization;

/// <summary>
/// Épica #14780 (IRUC) — quién puede gestionar los clientes de API de IRUC en core-api: solo <c>svc-iruc</c> (core-iruc),
/// con <c>aud=tramites</c> y el scope <c>platform.iruc.integraciones</c>. core-iruc solo lo usa después de comprobar que quien
/// actúa es Super Admin; el id de ese usuario viaja en <see cref="ActorHeader"/> y queda como autor de la acción.
/// </summary>
internal static class IrucIntegracionesServicioAuthorization
{
    public const string Policy = "ServiceIrucIntegraciones";
    public const string Scope = "platform.iruc.integraciones";
    public const string ClientId = "svc-iruc";
    public const string ActorHeader = "x-flit-actor-id";

    public static void Configure(AuthorizationPolicyBuilder policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
            .RequireAuthenticatedUser()
            .RequireAssertion(context => context.User.Identities.Any(EsCoreIrucConScope));
    }

    internal static bool EsCoreIrucConScope(ClaimsIdentity identity) =>
        identity.IsAuthenticated
        && string.Equals(identity.FindFirst("sub")?.Value, ClientId, StringComparison.Ordinal)
        && identity.HasClaim("aud", ServiceAudiences.Tramites)
        && identity.FindAll("scope").SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Contains(Scope, StringComparer.Ordinal);
}
