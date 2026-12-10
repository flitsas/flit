namespace Flit.Infrastructure.Persistence.Entities.Security;

/// <summary>
/// HU #14825 (Épica #14492, ADR-0097 B1): última actividad real de una sesión (latido del navegador). Una fila por <c>sid</c>.
/// </summary>
public sealed class SessionActivity
{
    public Guid Id { get; set; }

    /// <summary>Identificador de la sesión (claim <c>sid</c>); único.</summary>
    public string Sid { get; set; } = string.Empty;

    public Guid UserId { get; set; }

    public DateTimeOffset LastActivityAt { get; set; }

    public Identity.User User { get; set; } = null!;
}
