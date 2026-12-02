namespace Flit.Infrastructure.Persistence.Entities.Identity;

public sealed class User : Entities.Common.AuditableEntity
{
    public string Email { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    public string Status { get; set; } = "pending";

    public Guid? HomeTenantId { get; set; }

    /// <summary>HU #14825 (ADR-0097 A1): marca de corte; un token emitido antes (iat &lt;) deja de servir. Nulo = sin corte.</summary>
    public DateTimeOffset? SessionValidAfter { get; set; }
}
