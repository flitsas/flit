using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using Flit.Modules.Security.Domain.Auth;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Flit.Infrastructure.Security;

public sealed class JwtSettings
{
    public const string SectionName = "Jwt";

    public string Issuer { get; init; } = "https://api.flit.co";

    public string Audience { get; init; } = "flit-api";

    public string PrivateKeyPem { get; init; } = string.Empty;

    public string PrivateKeyPath { get; init; } = string.Empty;

    public int TokenLifetimeHours { get; init; } = 12;

    /// <summary>
    /// HU #12896 (A-03): sin llave privada configurada, crea una llave persistente en
    /// <c>security.jwt_signing_keys</c> (cifrada) en vez de una efímera. Apagada por defecto; la enciende el compose.
    /// </summary>
    public bool PersistSigningKey { get; init; }

    /// <summary>Identificador de la llave persistente. Rotar = cambiar este valor.</summary>
    public string SigningKeyId { get; init; } = "flit-api-v1";

    /// <summary>
    /// HU #12896 (A-03): la API valida firma, emisor, audiencia y vencimiento de sus propios tokens con la llave
    /// pública de la llave con que firma, aunque no haya <c>Jwt:PublicKeyPem</c>. Apagada por defecto.
    /// </summary>
    public bool ValidateIssuedTokens { get; init; }
}

public sealed class RsaJwtTokenIssuer(JwtKeyMaterial keyMaterial, IOptions<JwtSettings> options) : IJwtTokenIssuer
{
    private readonly JwtSettings _settings = options.Value;

    public IssuedAccessToken IssueToken(
        Guid userId,
        string email,
        Guid tenantId,
        string tenantName,
        string companyNit,
        string entityType,
        string tenantType,
        bool isGroupParent,
        IReadOnlyList<UserRoleSnapshot> roles,
        IReadOnlyList<string> permissionSlugs,
        string domain)
    {
        var credentials = new SigningCredentials(keyMaterial.SigningKey, SecurityAlgorithms.RsaSha256);
        var issuedAt = DateTime.UtcNow;
        var expires = issuedAt.AddHours(_settings.TokenLifetimeHours);
        var expiresInSeconds = (int)(_settings.TokenLifetimeHours * 3600);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new(JwtRegisteredClaimNames.Email, email),
            // HU #14826 (ADR-0097 A1): iat en segundos Unix; la API lo compara con identity.users.session_valid_after.
            new(JwtRegisteredClaimNames.Iat, new DateTimeOffset(issuedAt).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture), ClaimValueTypes.Integer64),
            new("tenant_id", tenantId.ToString()),
            new("tenant_name", tenantName),
            // HU #10616 (AC1/AC2/AC4) — nombre/NIT de la empresa u organismo de tránsito asociado
            // al tenant y tipo de entidad ("COMPANY" | "TRANSIT_OFFICE"). "company_name" reutiliza
            // el mismo valor que "tenant_name" (en este dominio el tenant ES la empresa/OT).
            // "company_nit" se emite igual (incluso vacío, AC4) sin romper la emisión del token.
            new("company_name", tenantName),
            new("company_nit", companyNit),
            new("entity_type", entityType),
            // HU #12345/#12406 — cabeza de red: el frontend lee estos claims para mostrar
            // "Red de clientes" sin consultar la API de compañías.
            new("tenant_type", tenantType),
            new("is_group_parent", isGroupParent ? "true" : "false", JsonClaimValueTypes.Json),
            // HU #12422 (ADR-0060 D3) — dominio de EMISIÓN de la sesión ("flit" | host de la red).
            // DomainBindingMiddleware (Flit.Api) lo compara contra el sello de cada petición.
            new("dom", domain),
        };

        // HU #10506 — multi-rol: un claim POR CADA rol activo (no uno solo), para que
        // RequireRole/IsInRole (que evalúan contra CUALQUIER claim que matchee el tipo
        // configurado) sigan funcionando sin cambios en las policies existentes.
        foreach (var role in roles)
        {
            claims.Add(new Claim("role_id", role.Id.ToString()));
            claims.Add(new Claim("role_code", role.Code));
            // "role" es el RoleClaimType que exige la policy SuperAdmin del módulo Admin
            // (HU #10189). Se emite además de "role_code" para que los tokens de login
            // sean válidos para RequireRole sin acoplar ambos módulos.
            claims.Add(new Claim("role", role.Code));
        }

        // Claim de conveniencia con el array explícito de roles (mismo cuidado que
        // "permissions": un solo elemento no debe colapsar a string plano — ver más abajo).
        var rolesJson = JsonSerializer.Serialize(roles.Select(r => new { id = r.Id, code = r.Code }));
        claims.Add(new Claim("roles", rolesJson, JsonClaimValueTypes.JsonArray));

        // Un solo Claim("permissions", ...) por slug colapsa a un string plano (no array) en el
        // JSON del token cuando permissionSlugs tiene exactamente un elemento — el serializador de
        // JwtSecurityToken solo emite un array JSON si hay 2+ claims del mismo tipo. Con roles OT
        // curados por SuperAdmin (con frecuencia 1 solo permiso) esto rompe el parseo del frontend
        // (que espera siempre un array). Se serializa explícitamente como JSON array, incluso vacío.
        claims.Add(new Claim(
            "permissions",
            JsonSerializer.Serialize(permissionSlugs),
            JsonClaimValueTypes.JsonArray));

        var token = new JwtSecurityToken(
            issuer: keyMaterial.Issuer,
            audience: keyMaterial.Audience,
            claims: claims,
            notBefore: issuedAt,
            expires: expires,
            signingCredentials: credentials);

        var handler = new JwtSecurityTokenHandler();
        return new IssuedAccessToken
        {
            Token = handler.WriteToken(token),
            ExpiresInSeconds = expiresInSeconds,
        };
    }
}
