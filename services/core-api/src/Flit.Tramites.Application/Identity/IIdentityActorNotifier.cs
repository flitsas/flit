namespace Flit.Tramites.Application.Identity;

/// <summary>
/// Bug #14720 — correo de FLIT al titular cuando una validación de Kyverum cierra en rechazo,
/// o cuando la persona pide reabrir el mismo enlace. Si hay <see cref="IdentityActorNotice.CaptureUrl"/>,
/// el correo lleva ese enlace. El canal de operación (<c>CorreosAlerta</c>) es otro aviso.
/// Nunca lanza y no registra el correo ni la URL.
/// </summary>
public sealed record IdentityActorNotice(
    Guid ValidationId,
    Guid TenantId,
    string? RecipientEmail,
    string? RecipientName,
    string? CaptureUrl);

public interface IIdentityActorNotifier
{
    /// <summary><c>true</c> si el canal aceptó el envío al titular.</summary>
    Task<bool> NotifyAsync(IdentityActorNotice notice, CancellationToken ct = default);
}
