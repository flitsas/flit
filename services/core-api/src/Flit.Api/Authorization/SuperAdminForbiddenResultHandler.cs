using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Authorization.Policy;

namespace Flit.Api.Authorization;

/// <summary>
/// Personaliza la respuesta 403 cuando la autorización falla, diferenciando entre:
/// <list type="bullet">
///   <item>Fallo por <see cref="PermissionRequirement"/> (HU #10165, AC3):
///         <c>{ code: "FORBIDDEN", message: "Permisos insuficientes" }</c></item>
///   <item>Fallo por rol (SuperAdmin, ot_admin u otras policies):
///         mensaje según la policy vía <c>ResolveForbiddenMessage</c>.</item>
/// </list>
///
/// El caso "no autenticado" (challenge → 401) se delega al handler por defecto.
/// </summary>
public sealed class SuperAdminForbiddenResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _defaultHandler = new();

    public async Task HandleAsync(
        RequestDelegate next,
        HttpContext context,
        AuthorizationPolicy policy,
        PolicyAuthorizationResult authorizeResult)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(authorizeResult);

        // HU #13081 — rutas externas (esquema ExternalClient): el pase es válido pero no trae el permiso.
        // Mismo formato que el resto de errores externos (problem+json con code), contrato v3.1 §3.
        if (authorizeResult.Forbidden && !context.Response.HasStarted
            && policy.AuthenticationSchemes.Contains(ExternalClientAuthorization.Scheme))
        {
            await ExternalProblem.WriteAsync(context, StatusCodes.Status403Forbidden, "insufficient_scope",
                "El token de acceso no tiene el permiso que exige este recurso.", context.RequestAborted).ConfigureAwait(false);
            return;
        }

        if (authorizeResult.Forbidden && !context.Response.HasStarted)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;

            // Si el fallo incluye un PermissionRequirement, usar el formato de permisos (HU #10165).
            var failedRequirements = authorizeResult.AuthorizationFailure?.FailedRequirements;
            // ModulePermissionRequirement (Feature #13105) es un permiso, no un rol: el mismo mensaje
            // que PermissionRequirement. Si no, un 403 de reportes o de crear trámite decía «se requiere rol SuperAdmin».
            var isPermissionFailure = failedRequirements is not null
                && (failedRequirements.OfType<PermissionRequirement>().Any()
                    || failedRequirements.OfType<ModulePermissionRequirement>().Any());

            if (isPermissionFailure)
            {
                await context.Response
                    .WriteAsJsonAsync(new
                    {
                        code = "FORBIDDEN",
                        message = "Permisos insuficientes",
                    })
                    .ConfigureAwait(false);
            }
            else
            {
                await context.Response
                    .WriteAsJsonAsync(new { error = ResolveForbiddenMessage(policy) })
                    .ConfigureAwait(false);
            }

            return;
        }

        await _defaultHandler
            .HandleAsync(next, context, policy, authorizeResult)
            .ConfigureAwait(false);
    }

    private static string ResolveForbiddenMessage(AuthorizationPolicy policy)
    {
        // HU #12859 (Feature #12848, Épica #12751) — document-precedence combina la OtModulePolicy
        // del grupo con OtAdminOrSuperAdminPolicy propia del endpoint (mismo patrón que
        // SuperAdminPolicy sobre Reglas/Requisitos, HU #12855). Se prioriza el mensaje de la policy
        // más específica SOLO cuando está presente; el resto de endpoints (que nunca la agregan)
        // no cambian de mensaje.
        if (policy.Requirements.OfType<OtAdminOrSuperAdminRequirement>().Any())
        {
            return AdminAuthorization.OtAdminOrSuperAdminForbiddenMessage;
        }

        if (policy.Requirements.OfType<OtModuleRequirement>().Any())
        {
            return AdminAuthorization.OtModuleForbiddenMessage;
        }

        var roles = policy.Requirements
            .OfType<RolesAuthorizationRequirement>()
            .SelectMany(r => r.AllowedRoles)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (roles.Contains(AdminAuthorization.OtAdminRole)
            && roles.Contains(AdminAuthorization.SuperAdminRole))
        {
            return AdminAuthorization.OtModuleForbiddenMessage;
        }

        return roles.Contains(AdminAuthorization.OtAdminRole)
            ? AdminAuthorization.OtAdminForbiddenMessage
            : AdminAuthorization.ForbiddenMessage;
    }
}
