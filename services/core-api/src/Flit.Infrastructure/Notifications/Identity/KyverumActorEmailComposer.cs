using System.Net;
using Flit.Modules.Security.Domain.Auth;

namespace Flit.Infrastructure.Notifications.Identity;

/// <summary>
/// Bug #14720 — correo de FLIT al titular tras un rechazo de Kyverum. Con enlace: la persona puede
/// volver a validar. Sin enlace: el rechazo quedó final. No nombra al proveedor y no incluye documento.
/// </summary>
public static class KyverumActorEmailComposer
{
    public const string TemplateConEnlace = "identidad.rechazo-enlace-nuevo";
    public const string TemplateSinEnlace = "identidad.rechazo-sin-enlace";

    public static (string Subject, string Html) ComposeConEnlace(
        string? recipientName, string link, EmailTheme theme, string assetsBaseUrl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(link);
        ArgumentNullException.ThrowIfNull(theme);

        var product = IdentityVerificationEmailLayout.ProductName(theme);
        var content = new IdentityVerificationEmailContent(
            Subject: $"[{product}] Tu validación de identidad no fue aprobada",
            Eyebrow: "Verificación de identidad",
            Title: "Necesitamos que vuelvas a validar tu identidad",
            IntroHtml: "Se agotaron los intentos de esta validación. El enlace siguiente abre una ronda nueva.",
            Steps: ["Abre el enlace en tu celular", "Vuelve a tomar las fotos", "Espera el resultado"],
            ButtonLabel: "Validar de nuevo",
            FallbackLinkIntro: "Si el botón no funciona, copia este enlace:",
            FooterNote: "El enlace es personal. Si no esperabas este correo, ignóralo.",
            BannerText: "La validación anterior no fue aprobada.",
            BannerTone: IdentityEmailBannerTone.Warning);
        var html = IdentityVerificationEmailLayout.Render(theme, assetsBaseUrl, recipientName, link, content);
        return (content.Subject, html);
    }

    public static (string Subject, string Html) ComposeSinEnlace(string? recipientName, EmailTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        var product = IdentityVerificationEmailLayout.ProductName(theme);
        var saludo = string.IsNullOrWhiteSpace(recipientName) ? "Hola." : $"Hola {WebUtility.HtmlEncode(recipientName.Trim())}.";
        var subject = $"[{product}] Tu validación de identidad no fue aprobada";
        var html =
            $"<p>{saludo}</p>"
            + "<p>Se agotaron los intentos de tu validación de identidad y no hay otro enlace disponible.</p>"
            + $"<p>Si necesitas continuar, escribe a {WebUtility.HtmlEncode(IdentityVerificationEmailLayout.SupportEmail)}.</p>";
        return (subject, html);
    }
}
