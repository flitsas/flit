using Flit.Modules.Security.Domain.Auth;

namespace Flit.Infrastructure.Notifications.Identity;

/// <summary>
/// Épica #14777 — remitente de los correos FLIT de identidad: <c>identidad.captura-manual</c>, <c>identidad.captura-manual-rechazo</c> e
/// <c>identidad.aviso-vencimiento-mandatario</c>. Sección <c>Notifications:IdentitySender</c> (env
/// <c>Notifications__IdentitySender__Email</c> / <c>__Name</c>). Cada valor vacío significa «el remitente actual del canal»: sin
/// configurar nada el comportamiento no cambia. El valor real de FLIT 1 está pendiente (H-2): NO hay valor por defecto.
/// </summary>
public sealed class IdentitySenderOptions
{
    public const string SectionName = "Notifications:IdentitySender";

    /// <summary>Dirección del remitente (cuenta autorizada en el servidor de correo); vacío = la del canal.</summary>
    public string? Email { get; set; }

    /// <summary>Nombre visible del remitente; vacío = el del canal (o el de la marca, si el correo sale con tema de marca).</summary>
    public string? Name { get; set; }
}

/// <summary>Aplica <see cref="IdentitySenderOptions"/> a un correo de identidad ya armado.</summary>
public static class IdentitySender
{
    /// <summary>
    /// Devuelve el mensaje con el remitente configurado. Sin configuración devuelve el mismo mensaje, intacto. El correo se aplica
    /// siempre (es una dirección de FLIT); el nombre solo cuando el mensaje NO sale con el tema de marca de una empresa, que conserva
    /// el nombre de su marca (HU #12430).
    /// </summary>
    public static EmailMessage Apply(EmailMessage message, IdentitySenderOptions? options)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (options is null)
            return message;

        var email = Normalize(options.Email);
        var name = Normalize(options.Name);
        if (email is null && name is null)
            return message;

        var brand = string.Equals(message.ThemeKind, "brand", StringComparison.Ordinal);
        return message with
        {
            SenderEmail = email ?? message.SenderEmail,
            SenderDisplayName = name is not null && !brand ? name : message.SenderDisplayName,
        };
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
