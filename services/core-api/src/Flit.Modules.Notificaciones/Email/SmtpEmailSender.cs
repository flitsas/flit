using System.Net.Sockets;
using Flit.Modules.Security.Domain.Auth;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using MimeKit;

namespace Flit.Infrastructure.Email;

/// <summary>
/// Envío de correo vía SMTP usando MailKit. Implementación por defecto fuera de dev.
/// HU #11358 AC1 — no lee <see cref="EmailMessage.TenantId"/> del contexto de request (no hay
/// HttpContext aquí ni se consulta ninguno): el tenant llega ya resuelto en el mensaje. Este
/// adaptador todavía no lo usa (reservado para el enrutamiento por canal de la HU #11362 y la
/// bitácora de la HU #11363); su sola presencia en el contrato es lo que exige el AC1.
/// AC2/AC3/AC4 — nunca lanza por un fallo de transporte: cada excepción conocida de MailKit se
/// mapea a una causa del catálogo cerrado <see cref="EmailSendOutcome"/> y el mensaje de vuelta
/// es siempre el texto genérico de <see cref="EmailSendResult.Failed"/> (nunca host, puerto,
/// credencial ni el texto crudo del proveedor).
/// La excepción original SÍ se registra vía <see cref="ILogger"/> (nivel Error, con el
/// <see cref="EmailSendOutcome"/> mapeado, host, puerto y remitente configurado — nunca la
/// contraseña) en cada rama <c>catch</c>, incluido el retorno temprano por configuración
/// incompleta: sin esto, un fallo de envío no dejaba ningún rastro diagnosticable en el servidor.
/// </summary>
public sealed partial class SmtpEmailSender(EmailSettings settings, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    public async Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(settings.Host)
            || string.IsNullOrWhiteSpace(settings.DefaultSenderEmail)
            || (!settings.DisableAuthentication && string.IsNullOrWhiteSpace(settings.DefaultSenderPassword)))
        {
            // No se loguea settings.DefaultSenderPassword ni fragmento alguno — host/puerto/remitente
            // sí, porque son datos de despliegue (no secretos) y son lo que hace falta para diagnosticar.
            LogConfigurationIncomplete(logger, settings.Host, settings.Port, settings.DefaultSenderEmail);
            return EmailSendResult.Failed(EmailSendOutcome.ConfigurationIncomplete);
        }

        var mime = BuildMimeMessage(settings, message);

        using var client = new SmtpClient();
        var socketOptions = settings.UseStartTls
            ? SecureSocketOptions.StartTls
            : SecureSocketOptions.Auto;

        try
        {
            client.CheckCertificateRevocation = settings.CheckCertificateRevocation;
            await client.ConnectAsync(settings.Host, settings.Port, socketOptions, cancellationToken);

            if (!settings.DisableAuthentication)
            {
                await client.AuthenticateAsync(
                    settings.DefaultSenderEmail,
                    settings.DefaultSenderPassword,
                    cancellationToken);
            }

            await client.SendAsync(mime, cancellationToken);
            await client.DisconnectAsync(quit: true, cancellationToken);

            return EmailSendResult.Sent;
        }
        catch (AuthenticationException ex)
        {
            const EmailSendOutcome outcome = EmailSendOutcome.AuthenticationFailed;
            LogSendFailed(logger, ex, outcome, settings.Host, settings.Port, settings.DefaultSenderEmail);
            return EmailSendResult.Failed(outcome);
        }
        catch (SmtpCommandException ex)
        {
            var outcome = MapCommandException(ex);
            LogSendFailed(logger, ex, outcome, settings.Host, settings.Port, settings.DefaultSenderEmail);
            return EmailSendResult.Failed(outcome) with { Detalle = DetalleSmtp(ex) };
        }
        catch (SmtpProtocolException ex)
        {
            const EmailSendOutcome outcome = EmailSendOutcome.ProviderUnavailable;
            LogSendFailed(logger, ex, outcome, settings.Host, settings.Port, settings.DefaultSenderEmail);
            return EmailSendResult.Failed(outcome);
        }
        catch (SocketException ex)
        {
            var outcome = ex.SocketErrorCode == SocketError.TimedOut
                ? EmailSendOutcome.TimedOut
                : EmailSendOutcome.ProviderUnavailable;
            LogSendFailed(logger, ex, outcome, settings.Host, settings.Port, settings.DefaultSenderEmail);
            return EmailSendResult.Failed(outcome);
        }
        catch (TimeoutException ex)
        {
            const EmailSendOutcome outcome = EmailSendOutcome.TimedOut;
            LogSendFailed(logger, ex, outcome, settings.Host, settings.Port, settings.DefaultSenderEmail);
            return EmailSendResult.Failed(outcome);
        }
        catch (IOException ex)
        {
            const EmailSendOutcome outcome = EmailSendOutcome.ProviderUnavailable;
            LogSendFailed(logger, ex, outcome, settings.Host, settings.Port, settings.DefaultSenderEmail);
            return EmailSendResult.Failed(outcome);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Red de seguridad: cualquier excepción de MailKit/TLS no enumerada explícitamente
            // arriba (p. ej. SslHandshakeException por un certificado que no valida, que MailKit
            // no deriva de AuthenticationException) cae aquí en vez de propagarse — el contrato
            // (AC2/AC3) es que este puerto NUNCA lanza por un fallo de transporte. La excepción
            // real, con su mensaje técnico y su stack trace, SÍ queda registrada (LogSendFailed,
            // primer argumento) en la traza de logs de esta clase; el EmailSendResult que ve el
            // llamador sigue siendo siempre el genérico (AC4), nunca el texto técnico crudo.
            const EmailSendOutcome outcome = EmailSendOutcome.ProviderUnavailable;
            LogSendFailed(logger, ex, outcome, settings.Host, settings.Port, settings.DefaultSenderEmail);
            return EmailSendResult.Failed(outcome);
        }
    }

    /// <summary>
    /// HU #12430 AC1/AC3/AC6 — nombre visible EFECTIVAMENTE aplicado al <c>From</c>: el saneado de
    /// <see cref="EmailMessage.SenderDisplayName"/> (nombre de plataforma de la marca, cuando el
    /// composer lo resolvió con <c>EmailTheme.IsBrand</c>) o, si viene vacío/nulo/queda vacío tras
    /// sanear, <see cref="EmailSettings.DefaultSenderName"/> — el remitente que existía antes de
    /// esta historia. Función pura (sin red) para poder probarla sin abrir un socket SMTP.
    /// </summary>
    internal static string ResolveSenderName(EmailSettings settings, EmailMessage message) =>
        SenderDisplayNameSanitizer.Sanitize(message.SenderDisplayName) ?? settings.DefaultSenderName;

    /// <summary>
    /// Épica #14777 — dirección del <c>From</c>: la de <see cref="EmailMessage.SenderEmail"/> si viene y es una dirección válida (los
    /// correos de identidad con remitente configurado); si no, la del canal (<see cref="EmailSettings.DefaultSenderEmail"/>), que es
    /// el comportamiento de siempre. Función pura (sin red).
    /// </summary>
    internal static string ResolveSenderEmail(EmailSettings settings, EmailMessage message)
    {
        var requested = message.SenderEmail?.Trim();
        return !string.IsNullOrEmpty(requested) && MailboxAddress.TryParse(requested, out var parsed) && parsed is MailboxAddress mailbox
            && mailbox.Address.Contains('@', StringComparison.Ordinal)
            ? mailbox.Address
            : settings.DefaultSenderEmail;
    }

    /// <summary>
    /// Épica #14915 — dirección del <c>Reply-To</c>: la de <see cref="EmailMessage.ReplyToEmail"/> solo si es UNA dirección válida
    /// (sin lista, sin nombre visible, sin saltos de línea); si no, <c>null</c> y el correo sale sin Reply-To, como siempre.
    /// Función pura (sin red).
    /// </summary>
    internal static string? ResolveReplyTo(EmailMessage message)
    {
        var requested = message.ReplyToEmail?.Trim();
        if (string.IsNullOrEmpty(requested) || requested.Contains(',', StringComparison.Ordinal) || requested.Contains(';', StringComparison.Ordinal)
            || requested.Any(char.IsControl))
            return null;
        return MailboxAddress.TryParse(requested, out var parsed) && parsed is MailboxAddress mailbox
            && string.Equals(mailbox.Address, requested, StringComparison.OrdinalIgnoreCase)
            && mailbox.Address.Contains('@', StringComparison.Ordinal)
            ? mailbox.Address
            : null;
    }

    /// <summary>
    /// <see cref="SmtpErrorCode"/> distingue destinatario de contenido con precisión; para el
    /// resto de comandos rechazados el <see cref="SmtpStatusCode"/> numérico decide entre
    /// límite de tasa y proveedor no disponible (heurística documentada, no una tabla oficial
    /// de MailKit).
    /// </summary>
    private static EmailSendOutcome MapCommandException(SmtpCommandException ex) => ex.ErrorCode switch
    {
        SmtpErrorCode.RecipientNotAccepted => EmailSendOutcome.RecipientRejected,
        SmtpErrorCode.MessageNotAccepted => EmailSendOutcome.ContentRejected,
        _ => MapByStatusCode(ex.StatusCode),
    };

    /// <summary>
    /// HU #13359 — qué respondió el servidor, para quien decide qué hacer con un correo en mensajes muertos: el código
    /// SMTP y el extendido (p. ej. <c>SMTP 554 5.2.2 · buzón lleno</c>), con una lectura en español de los conocidos. Solo códigos: el texto crudo del servidor no sale de aquí (misma frontera que <see cref="EmailSendResult"/>).
    /// </summary>
    internal static string DetalleSmtp(SmtpCommandException ex)
    {
        var extendido = CodigoExtendido().Match(ex.Message);
        var codigo = extendido.Success ? $"SMTP {(int)ex.StatusCode} {extendido.Value}" : $"SMTP {(int)ex.StatusCode}";
        var lectura = (extendido.Success ? extendido.Value : null) switch
        {
            "5.2.2" or "4.2.2" => "buzón lleno",
            "5.1.1" or "5.1.10" => "el destinatario no existe",
            "5.1.8" or "5.7.1" => "rechazado por política del servidor",
            "5.2.3" or "5.3.4" => "mensaje demasiado grande",
            "5.7.708" or "5.7.705" or "5.7.750" => "cuenta remitente bloqueada por el proveedor",
            _ => null,
        };
        return lectura is null ? codigo : $"{codigo} · {lectura}";
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\b[245]\.\d{1,3}\.\d{1,3}\b")]
    private static partial System.Text.RegularExpressions.Regex CodigoExtendido();

    internal static MimeMessage BuildMimeMessage(EmailSettings settings, EmailMessage message)
    {
        var mime = new MimeMessage();
        // HU #12430 AC1/AC3/AC6 — el nombre visible puede venir de la marca del tenant (saneado
        // contra inyección de cabeceras); la DIRECCIÓN de envío NUNCA cambia: siempre es la de FLIT
        // configurada por ambiente (settings.DefaultSenderEmail), sin importar el tema.
        var senderName = ResolveSenderName(settings, message);
        mime.From.Add(new MailboxAddress(senderName, ResolveSenderEmail(settings, message)));
        mime.To.Add(new MailboxAddress(message.ToName, message.ToEmail));

        // Épica #14775 (HU 2.2, ADR-0091) — destinatarios adicionales en el encabezado Para (To).
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { message.ToEmail.Trim() };
        foreach (var extra in message.AdditionalToEmails)
        {
            if (string.IsNullOrWhiteSpace(extra))
                continue;
            var trimmed = extra.Trim();
            if (seen.Add(trimmed) && MailboxAddress.TryParse(trimmed, out var parsed))
                mime.To.Add(parsed);
        }

        if (ResolveReplyTo(message) is { } replyTo)
            mime.ReplyTo.Add(new MailboxAddress(string.Empty, replyTo));

        foreach (var bcc in message.BccEmails)
        {
            if (!string.IsNullOrWhiteSpace(bcc))
                mime.Bcc.Add(MailboxAddress.Parse(bcc.Trim()));
        }

        mime.Subject = message.Subject;
        var bodyBuilder = new BodyBuilder { HtmlBody = message.HtmlBody };
        foreach (var attachment in message.Attachments)
            bodyBuilder.Attachments.Add(attachment.FileName, attachment.Content);
        mime.Body = bodyBuilder.ToMessageBody();
        return mime;
    }

    private static EmailSendOutcome MapByStatusCode(SmtpStatusCode statusCode) => statusCode switch
    {
        SmtpStatusCode.InsufficientStorage => EmailSendOutcome.RateLimited,
        SmtpStatusCode.MailboxBusy => EmailSendOutcome.RateLimited,
        SmtpStatusCode.TransactionFailed => EmailSendOutcome.ContentRejected,
        SmtpStatusCode.ExceededStorageAllocation => EmailSendOutcome.ContentRejected,
        _ => EmailSendOutcome.ProviderUnavailable,
    };

    // NUNCA agregar settings.DefaultSenderPassword (ni un fragmento) a ninguno de estos mensajes.
    // Host/puerto/remitente sí: son datos de despliegue, no secretos, y son lo que hace falta para
    // diagnosticar un fallo de transporte SMTP. El destinatario (message.ToEmail) tampoco se loguea
    // aquí — es dato personal (Ley 1581) y esta clase ni siquiera lo necesita en las ramas de fallo.

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "SMTP: configuración incompleta, no se intentó el envío (host={Host}, puerto={Port}, "
            + "remitente={SenderEmail}).")]
    private static partial void LogConfigurationIncomplete(ILogger logger, string host, int port, string senderEmail);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "SMTP: fallo al enviar el correo, causa={Outcome} (host={Host}, puerto={Port}, "
            + "remitente={SenderEmail}).")]
    private static partial void LogSendFailed(
        ILogger logger, Exception exception, EmailSendOutcome outcome, string host, int port, string senderEmail);
}
