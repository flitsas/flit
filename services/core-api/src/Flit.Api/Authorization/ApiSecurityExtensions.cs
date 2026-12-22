using System.Security.Cryptography;
using System.Text;
using Flit.Admin.Domain.Integrations;
using Flit.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Flit.Api.Authorization;

/// <summary>
/// Configura la autenticación JWT y la policy SuperAdmin de Flit.Api (HU #10189, RF01).
///
/// La validación SuperAdmin vive en Flit.Api (no en el Gateway, que relaja JWT en
/// Development). Si no hay llave pública configurada (<c>Jwt:PublicKeyPem</c> o
/// <c>Jwt:PublicKeyPath</c>) se autentica el token sin validar la firma — modo
/// transitorio coherente con el Gateway mientras el login no es obligatorio — salvo que
/// <c>Jwt:ValidateIssuedTokens</c> esté encendida (HU #12896): entonces valida con la llave de firma propia.
/// </summary>
public static class ApiSecurityExtensions
{
    /// <summary>Esquema/policy del SERVICE-TOKEN gRPC este-oeste (core-ict → core-api). Aislado del token de plataforma.</summary>
    public const string IctServiceScheme = "IctService";
    public const string IctServicePolicy = "IctService";

    /// <summary>Policy del gRPC de catálogos (HU #13459): token de servicio de Identidad con el scope de catálogos.</summary>
    public const string CatalogosServicioPolicy = "CatalogosServicio";
    public const string PersonaNaturalServicioPolicy = "PersonaNaturalServicio";

    public static IServiceCollection AddApiSecurity(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        // Epic #13217 (HU #13232): el JWT de la plataforma (de siempre y del hub) se valida igual en core-identity.
        services.AddFlitTokenValidation(configuration, environment);

        // Service-token gRPC este-oeste (ICT): esquema JwtBearer APARTE con secreto compartido (HMAC),
        // aislado del token de plataforma. Solo lo consume la policy IctServicePolicy en los gRPC services
        // (IctOrchestration). Sin secreto configurado → llave aleatoria = fail-closed
        // (ningún token real valida). El secreto real llega por Ict__ServiceToken__Secret (env/appsettings).
        var svcSecret = configuration["Ict:ServiceToken:Secret"];
        var svcIssuer = configuration["Ict:ServiceToken:Issuer"] ?? "flit-ict-svc";
        var svcAudience = configuration["Ict:ServiceToken:Audience"] ?? "flit-internal";
        var svcKey = string.IsNullOrWhiteSpace(svcSecret)
            ? new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(48))
            : new SymmetricSecurityKey(Encoding.UTF8.GetBytes(svcSecret));

        services.AddAuthentication().AddJwtBearer(IctServiceScheme, options =>
        {
            options.MapInboundClaims = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = svcIssuer,
                ValidateAudience = true,
                ValidAudience = svcAudience,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = svcKey,
                ClockSkew = TimeSpan.FromMinutes(1),
            };
        });

        // HU #13087 (Épica #12737, ADR-0067) — pase de los clientes de integración externos: esquema
        // APARTE con emisor, audiencia y llave propios (ExternalJwtKeyMaterial, compartida con el emisor en
        // este mismo proceso). Sin llave fuera de Development la llave existe pero nada la firma: cerrado.
        services.AddAuthentication().AddJwtBearer(ExternalClientAuthorization.Scheme, _ => { });
        services.AddOptions<JwtBearerOptions>(ExternalClientAuthorization.Scheme)
            .Configure<ExternalJwtKeyMaterial>((options, keyMaterial) =>
            {
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = keyMaterial.Issuer,
                    ValidateAudience = true,
                    ValidAudience = keyMaterial.Audience,
                    ValidateLifetime = true,
                    RequireExpirationTime = true,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = keyMaterial.IsAvailable
                        ? keyMaterial.SigningKey
                        : new RsaSecurityKey(RSA.Create(2048)),
                    ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                    ClockSkew = TimeSpan.FromSeconds(30),
                };

                // HU #13081 — sin pase, pase caducado o de otro emisor: 401 en problem+json con code
                // invalid_token, como el resto de errores externos (contrato v3.1 §2).
                options.Events = new JwtBearerEvents
                {
                    OnChallenge = async context =>
                    {
                        context.HandleResponse();
                        context.Response.Headers.WWWAuthenticate = "Bearer";
                        // HU #15205 — solo las rutas marcadas (hoy, la consulta de IRUC) suman su «codigo».
                        var codigo = context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<ExternalUnauthorizedCode>()?.Codigo;
                        await ExternalProblem.WriteWithCodigoAsync(context.HttpContext, StatusCodes.Status401Unauthorized,
                            "invalid_token",
                            "Falta el token de acceso o no es válido para este recurso.",
                            codigo,
                            context.HttpContext.RequestAborted).ConfigureAwait(false);
                    },
                };
            });

        services.AddAuthorizationBuilder()
            .AddPolicy(AdminAuthorization.SuperAdminPolicy, policy => policy.RequireSuperAdmin())
            .AddPolicy(AdminAuthorization.AdminCompanyPolicy, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new AdminCompanyRequirement()))
            .AddPolicy(AdminAuthorization.GroupHeadCompanyPolicy, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new GroupHeadCompanyRequirement()))
            .AddPolicy(AdminAuthorization.MarcaBlancaHeadCompanyPolicy, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new MarcaBlancaHeadCompanyRequirement()))
            .AddPolicy(AdminAuthorization.OtAdminPolicy, policy => policy
                .RequireAuthenticatedUser()
                .RequireRole(AdminAuthorization.OtAdminRole))
            .AddPolicy(AdminAuthorization.UserAdminPolicy, policy => policy
                .RequireAuthenticatedUser()
                .RequireRole(
                    AdminAuthorization.SuperAdminRole,
                    AdminAuthorization.AdminCompanyRole,
                    AdminAuthorization.OtAdminRole))
            .AddPolicy(AdminAuthorization.PermissionOverridesAdminPolicy, policy => policy
                .RequireAuthenticatedUser()
                .RequireRole(
                    AdminAuthorization.SuperAdminRole,
                    AdminAuthorization.AdminCompanyRole,
                    AdminAuthorization.OtAdminRole,
                    AdminAuthorization.AdminTramitesRole))
            .AddPolicy(AdminAuthorization.OtModulePolicy, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new OtModuleRequirement()))
            // HU #12859 (Feature #12848, Épica #12751) — SuperAdmin u ot_admin exclusivamente,
            // sin el bypass de entity_type=TRANSIT_OFFICE de OtModulePolicy (solo Prelación).
            .AddPolicy(AdminAuthorization.OtAdminOrSuperAdminPolicy, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new OtAdminOrSuperAdminRequirement()))
            // gRPC ICT: el service-token HMAC de siempre (esquema IctService, scope ict.orchestration) y, con
            // Ict:ServiceToken:AcceptIdentity, el token de servicio de Identidad de svc-ict (HU #13335).
            .AddPolicy(IctServicePolicy, policy => IctServiceAuthorization.Configure(policy, configuration, svcIssuer))
            .AddPolicy(CatalogosServicioPolicy, CatalogosServicioAuthorization.Configure)
            // HU #13731 — ListarTiposTramite: además del scope, solo los clientes de la lista (svc-diagnostico).
            .AddPolicy(CatalogoTiposTramiteAuthorization.Policy, policy => CatalogoTiposTramiteAuthorization.Configure(policy, configuration))
            .AddPolicy(PersonaNaturalServicioPolicy, PersonaNaturalServicioAuthorization.Configure)
            // ADR-0084 — borradores desde Diagnóstico: solo svc-diagnostico con platform.tramites.derivacion.
            .AddPolicy(DiagnosticoDerivacionServicioAuthorization.Policy, DiagnosticoDerivacionServicioAuthorization.Configure)
            // ADR-0089 (HU #14587) — usuarios de Diagnóstico: solo svc-diagnostico con platform.usuarios.diagnostico[.conteos].
            .AddPolicy(DiagnosticoUsuariosServicioAuthorization.Policy, DiagnosticoUsuariosServicioAuthorization.Configure)
            .AddPolicy(DiagnosticoUsuariosServicioAuthorization.PolicyConteos, DiagnosticoUsuariosServicioAuthorization.ConfigureConteos)
            // HU #14694 — usuarios por producto generalizados: cada cliente del mapa con el scope de su producto
            // (svc-diagnostico → platform.usuarios.diagnostico[.conteos], svc-impuestos → platform.usuarios.impuestos[.conteos]).
            .AddPolicy(UsuariosProductoServicioAuthorization.Policy, UsuariosProductoServicioAuthorization.Configure)
            .AddPolicy(UsuariosProductoServicioAuthorization.PolicyConteos, UsuariosProductoServicioAuthorization.ConfigureConteos)
            // ADR-0091 — configuración de IA con la llave sellada: solo svc-diagnostico con platform.ia.diagnostico.
            .AddPolicy(DiagnosticoIaServicioAuthorization.Policy, DiagnosticoIaServicioAuthorization.Configure)
            // HU #13087 — endpoints externos: solo el esquema ExternalClient y el permiso del pase.
            .AddPolicy(ExternalClientAuthorization.TramitesReadPolicy, policy => policy
                .AddAuthenticationSchemes(ExternalClientAuthorization.Scheme)
                .RequireAuthenticatedUser()
                .RequireClaim(ExternalClientAuthorization.ScopeClaim, ExternalScopes.TramitesRead))
            .AddPolicy(ExternalClientAuthorization.TramitesPiiReadPolicy, policy => policy
                .AddAuthenticationSchemes(ExternalClientAuthorization.Scheme)
                .RequireAuthenticatedUser()
                .RequireClaim(ExternalClientAuthorization.ScopeClaim, ExternalScopes.TramitesPiiRead))
            // HU #13263 — envío de adjuntos: permiso propio, no basta con el de lectura.
            .AddPolicy(ExternalClientAuthorization.AttachmentsWritePolicy, policy => policy
                .AddAuthenticationSchemes(ExternalClientAuthorization.Scheme)
                .RequireAuthenticatedUser()
                .RequireClaim(ExternalClientAuthorization.ScopeClaim, ExternalScopes.AttachmentsWrite))
            // Épica #14780 — consultas de IRUC por API: el pase debe traer el alcance de IRUC y la compañía.
            .AddPolicy(ExternalClientAuthorization.IrucConsultasPolicy, policy => policy
                .AddAuthenticationSchemes(ExternalClientAuthorization.Scheme)
                .RequireAuthenticatedUser()
                .RequireClaim(ExternalClientAuthorization.ScopeClaim, ExternalScopes.IrucConsultas)
                .RequireClaim(ExternalClientAuthorization.CompanyIdClaim))
            // Épica #14780 — gestión de clientes de API de IRUC: solo svc-iruc con su scope (core-iruc ya validó al Super Admin).
            .AddPolicy(IrucIntegracionesServicioAuthorization.Policy, IrucIntegracionesServicioAuthorization.Configure);

        services.AddSingleton<IAuthorizationMiddlewareResultHandler, SuperAdminForbiddenResultHandler>();

        return services;
    }
}
