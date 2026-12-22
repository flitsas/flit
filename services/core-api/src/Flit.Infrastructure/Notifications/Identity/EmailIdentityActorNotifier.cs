using Flit.Infrastructure.Notifications.Theme;
using Flit.Modules.Security.Domain.Auth;
using Flit.Tramites.Application.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Flit.Infrastructure.Notifications.Identity;

/// <summary>
/// Bug #14720 — envía al titular el correo de rechazo (con enlace nuevo, si lo hay) por el mismo
/// canal que el resto de avisos. No registra el correo ni la URL. Nunca lanza.
/// </summary>
public sealed partial class EmailIdentityActorNotifier(
    IEmailSender emailSender,
    IEmailThemeResolver themeResolver,
    IOptions<NotificationEmailAssetsOptions> assetsOptions,
    ILogger<EmailIdentityActorNotifier> logger) : IIdentityActorNotifier
{
    public async Task<bool> NotifyAsync(IdentityActorNotice notice, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(notice);
        if (string.IsNullOrWhiteSpace(notice.RecipientEmail))
            return false;

        try
        {
            var theme = await themeResolver.ResolveAsync(notice.TenantId, ct).ConfigureAwait(false);
            var conEnlace = !string.IsNullOrWhiteSpace(notice.CaptureUrl);
            var (subject, html) = conEnlace
                ? KyverumActorEmailComposer.ComposeConEnlace(notice.RecipientName, notice.CaptureUrl!, theme, assetsOptions.Value.BaseUrl)
                : KyverumActorEmailComposer.ComposeSinEnlace(notice.RecipientName, theme);

            var message = new EmailMessage(
                notice.TenantId,
                conEnlace ? KyverumActorEmailComposer.TemplateConEnlace : KyverumActorEmailComposer.TemplateSinEnlace,
                notice.RecipientEmail.Trim(),
                notice.RecipientName ?? string.Empty,
                subject,
                html)
            {
                ThemeKind = theme.KindWireValue,
                ThemeVersion = theme.IsBrand ? theme.Version : null,
                SenderDisplayName = theme.IsBrand ? theme.PlatformName : null,
            };

            var result = await emailSender.SendAsync(message, ct).ConfigureAwait(false);
            if (!result.Success)
                LogSendFailed(logger, notice.ValidationId, result.Outcome);
            return result.Success;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogSendError(logger, notice.ValidationId, ex.GetType().Name);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Identidad: el correo al titular de la validación {ValidationId} no salió ({Outcome}).")]
    private static partial void LogSendFailed(ILogger logger, Guid validationId, EmailSendOutcome outcome);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Identidad: error al enviar el correo al titular de la validación {ValidationId} ({ErrorType}).")]
    private static partial void LogSendError(ILogger logger, Guid validationId, string errorType);
}
