namespace Flit.Modules.Security.Domain.Auth;

/// <summary>
/// Mensaje de correo listo para enviar (cuerpo HTML ya compuesto).
/// </summary>
/// <param name="TenantId">
/// HU #11358 AC1 — tenant explícito de la solicitud. Quien construye el mensaje DEBE
/// suministrarlo (parámetro posicional, sin valor por defecto); ninguna implementación de
/// transporte (<see cref="Flit.Infrastructure.Email.SmtpEmailSender"/> ni
/// <see cref="Flit.Infrastructure.Email.ConsoleEmailSender"/>, ver comentario allí) lo infiere
/// del contexto de request. Es <c>Guid?</c> porque hay un caso legítimo sin tenant resoluble:
/// recuperación de contraseña de un usuario sin ninguna asignación de rol activa (ver
/// <see cref="PasswordRecoveryUser"/>) — el valor null sigue siendo "suministrado
/// explícitamente", solo que no hay tenant que suministrar.
/// </param>
/// <param name="TemplateKey">
/// HU #11363 AC1 — id ESTABLE de la plantilla usada (mismo vocabulario que
/// <c>NotificationTemplateCatalog.TemplateIds</c> en <c>Flit.Infrastructure</c>, p. ej.
/// <c>"security.forgot-password"</c>). Se repite como literal escrito a mano en cada llamador
/// en vez de referenciar el catálogo — este proyecto (Domain) no puede depender de
/// Infrastructure, y el catálogo mismo declara sus ids como "literales estables" a propósito.
/// Lo consume el decorador de bitácora (<c>NotificationDeliveryLoggingEmailSender</c>); ninguna
/// implementación de transporte lo usa para enviar.
/// </param>
public sealed record EmailMessage(
    Guid? TenantId, string TemplateKey, string ToEmail, string ToName, string Subject, string HtmlBody)
{
    public IReadOnlyList<EmailAttachment> Attachments { get; init; } = [];

    /// <summary>Copia oculta. Vacío en invitaciones, reset y reportes.</summary>
    public IReadOnlyList<string> BccEmails { get; init; } = [];

    /// <summary>
    /// Épica #14775 (HU 2.2, ADR-0091) — destinatarios adicionales en el encabezado <c>Para</c> (<c>To</c>)
    /// junto a <see cref="ToEmail"/>. Aditivo: vacío por defecto para no alterar ningún envío existente.
    /// </summary>
    public IReadOnlyList<string> AdditionalToEmails { get; init; } = [];

    /// <summary>
    /// HU #12428 AC5 — <c>"flit"</c> | <c>"brand"</c>, el tema QUE YA SE APLICÓ al componer
    /// <see cref="HtmlBody"/> (nunca se resuelve aquí). <c>null</c> cuando el composer que armó este
    /// mensaje todavía no participa de la resolución de tema (AC8 pendiente en ese punto). Lo
    /// consume <c>NotificationDeliveryLoggingEmailSender</c> para dejar traza en
    /// <c>admin.notification_delivery_logs.theme_kind</c>; ninguna implementación de transporte lo
    /// usa para enviar.
    /// </summary>
    public string? ThemeKind { get; init; }

    /// <summary><c>tenant_brandings.published_version</c> aplicada (solo con <c>ThemeKind = "brand"</c>).</summary>
    public int? ThemeVersion { get; init; }

    /// <summary>
    /// HU #12430 — nombre visible del remitente a aplicar por el transporte (<c>SmtpEmailSender</c>).
    /// Declarada en esta historia (#12428) como propiedad ADITIVA sin consumidor todavía: ningún
    /// transporte la lee hasta que #12430 la conecte.
    /// </summary>
    public string? SenderDisplayName { get; init; }

    /// <summary>
    /// Épica #14777 — dirección del remitente a aplicar por el transporte SMTP (<c>From</c>). <c>null</c> (lo normal) = la del canal
    /// (<c>EmailSettings.DefaultSenderEmail</c>), sin cambio de comportamiento. Hoy solo la fijan los correos de identidad con
    /// <c>Notifications:IdentitySender:Email</c>. Si no es una dirección válida el transporte la ignora y usa la del canal. La
    /// autenticación SMTP sigue siendo con la cuenta del canal; el canal Renting ignora este campo (su remitente es el configurado).
    /// </summary>
    public string? SenderEmail { get; init; }

    /// <summary>
    /// Épica #14915 — dirección para la cabecera <c>Reply-To</c> (una sola). <c>null</c> (lo normal) = sin Reply-To, como siempre.
    /// El transporte SMTP la ignora si no es una dirección válida; el canal Renting la ignora siempre. Hoy solo la fija
    /// core-notificaciones para los derechos de petición de Comparendos.
    /// </summary>
    public string? ReplyToEmail { get; init; }
}

/// <summary>Archivo adjunto de un <see cref="EmailMessage"/> (Reportes 2.0, HU-D).</summary>
public sealed record EmailAttachment(string FileName, string ContentType, byte[] Content);

/// <summary>
/// HU #11358 AC2 — catálogo CERRADO de causas de un intento de envío. <see cref="Sent"/> es la
/// única causa de éxito; las siete restantes son las ÚNICAS causas de fallo que
/// <see cref="IEmailSender"/> puede reportar. Ninguna implementación puede inventar una causa
/// fuera de este catálogo — mapea cualquier fallo no reconocido a la causa genérica más cercana
/// (normalmente <see cref="ProviderUnavailable"/>).
/// </summary>
public enum EmailSendOutcome
{
    /// <summary>Éxito: el proveedor aceptó el mensaje para entrega.</summary>
    Sent,

    /// <summary>El proveedor rechazó las credenciales de la cuenta remitente.</summary>
    AuthenticationFailed,

    /// <summary>El proveedor rechazó al destinatario (buzón inexistente, dominio inválido, etc.).</summary>
    RecipientRejected,

    /// <summary>El proveedor rechazó el contenido del mensaje (tamaño, formato, política de contenido).</summary>
    ContentRejected,

    /// <summary>Se alcanzó un límite de tasa/cuota del proveedor.</summary>
    RateLimited,

    /// <summary>El proveedor no está disponible (conexión rechazada, error de protocolo, 5xx transitorio).</summary>
    ProviderUnavailable,

    /// <summary>La operación agotó el tiempo de espera antes de obtener respuesta del proveedor.</summary>
    TimedOut,

    /// <summary>La configuración del transporte (host, credenciales, remitente) está incompleta.</summary>
    ConfigurationIncomplete,

    /// <summary>
    /// Éxito parcial (HU #13359): el correo quedó como trabajo para Notificaciones, que es quien lo entrega. Si llegó
    /// o no lo dice el registro de entregas de Notificaciones, no quien lo encoló.
    /// </summary>
    Queued,
}

/// <summary>
/// HU #11358 AC2/AC4 — resultado tipado de un intento de envío. <see cref="Message"/> es SIEMPRE
/// el texto genérico asociado a <see cref="Outcome"/> (ver <see cref="Failed"/>): nunca lleva
/// host, puerto, credencial ni el mensaje técnico crudo que devolvió el proveedor. Esa es la
/// frontera que impide que un fallo de autenticación SMTP, por ejemplo, filtre la contraseña de
/// la cuenta remitente hacia el llamador.
/// </summary>
public sealed record EmailSendResult(bool Success, EmailSendOutcome Outcome, string Message)
{
    /// <summary>
    /// HU #11364 AC2 — <c>true</c> cuando el ADAPTADOR DE CANAL (hoy, únicamente Renting fuera de
    /// producción; ver <c>RentingRecipientOverride</c>) sustituyó el destinatario real por uno de
    /// desvío ANTES de enviar. Propiedad no posicional, con default <c>false</c>, para que ningún
    /// llamador existente (SMTP, consola, los `Failed(outcome)`/`Sent` de abajo) tenga que cambiar:
    /// solo <c>RentingEmailApiSender</c> la enciende, con un <c>with</c> expression, sobre el
    /// resultado que ya construyó. El decorador de bitácora (HU #11363,
    /// <c>NotificationDeliveryLoggingEmailSender</c>) la lee para dejar la marca en
    /// <c>admin.notification_delivery_logs.recipient_diverted</c> — la fila ya lleva el destinatario
    /// REAL (lo toma de <see cref="EmailMessage"/>, antes de que el adaptador lo sustituya); sin
    /// esta marca, esa fila afirmaría (falsamente) que el correo llegó a ese destinatario.
    /// </summary>
    public bool RecipientDiverted { get; init; }

    /// <summary>
    /// HU #13359 — qué respondió el proveedor, en códigos (p. ej. <c>SMTP 554 5.2.2 · buzón lleno</c>),
    /// para decidir qué hacer con un correo en mensajes muertos. Nunca el texto crudo del proveedor ni datos del
    /// despliegue; <c>null</c> cuando el transporte no tiene nada más que la causa.
    /// </summary>
    public string? Detalle { get; init; }

    /// <summary>
    /// HU #11362/#11363 — canal REALMENTE usado para este intento
    /// (<c>Flit.Admin.Domain.Companies.Settings.TenantSettingsCodes.ChannelFlitSmtp</c> /
    /// <c>ChannelTenantApi</c>), o <c>null</c> cuando quien construyó el resultado no participa del
    /// enrutamiento por canal (los adaptadores de transporte — <c>SmtpEmailSender</c>,
    /// <c>ConsoleEmailSender</c>, <c>RentingEmailApiSender</c> — no lo fijan; solo lo fija
    /// <c>TenantChannelEmailRouter</c>, que es quien decide por cuál de los dos transportes salió el
    /// mensaje). Propiedad no posicional, con default <c>null</c>, por la misma razón que
    /// <see cref="RecipientDiverted"/>: ningún llamador existente cambia. La consume
    /// <c>NotificationDeliveryLoggingEmailSender</c> (HU #11363) para dejar el canal EFECTIVO en
    /// <c>admin.notification_delivery_logs.channel</c> — nunca una constante fija, porque desde la
    /// HU #11362 el canal puede variar por tenant.
    /// </summary>
    public string? Channel { get; init; }

    /// <summary>Éxito: el proveedor aceptó el mensaje.</summary>
    public static readonly EmailSendResult Sent = new(true, EmailSendOutcome.Sent, "Correo enviado.");

    /// <summary>Éxito parcial: el correo quedó en cola para Notificaciones (HU #13359).</summary>
    public static readonly EmailSendResult Queued = new(true, EmailSendOutcome.Queued, "Encolado en Notificaciones.");

    /// <summary>
    /// Construye un resultado de fallo con el mensaje genérico de <paramref name="outcome"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Si <paramref name="outcome"/> es <see cref="EmailSendOutcome.Sent"/> o <see cref="EmailSendOutcome.Queued"/> —
    /// no son causas de fallo.
    /// </exception>
    public static EmailSendResult Failed(EmailSendOutcome outcome)
    {
        if (!GenericMessages.TryGetValue(outcome, out var message))
        {
            throw new ArgumentOutOfRangeException(
                nameof(outcome), outcome, "Sent y Queued no son causas de fallo.");
        }

        return new EmailSendResult(false, outcome, message);
    }

    private static readonly Dictionary<EmailSendOutcome, string> GenericMessages =
        new Dictionary<EmailSendOutcome, string>
        {
            [EmailSendOutcome.AuthenticationFailed] = "No fue posible autenticar con el proveedor de correo.",
            [EmailSendOutcome.RecipientRejected] = "El proveedor de correo rechazó al destinatario.",
            [EmailSendOutcome.ContentRejected] = "El proveedor de correo rechazó el contenido del mensaje.",
            [EmailSendOutcome.RateLimited] = "Se alcanzó el límite de envíos del proveedor de correo.",
            [EmailSendOutcome.ProviderUnavailable] = "El proveedor de correo no está disponible en este momento.",
            [EmailSendOutcome.TimedOut] = "El envío del correo agotó el tiempo de espera.",
            [EmailSendOutcome.ConfigurationIncomplete] = "La configuración de correo está incompleta.",
        };
}

/// <summary>
/// Puerto de envío de correo. La implementación (SMTP/MailKit o consola en dev) vive
/// en la capa de infraestructura.
/// </summary>
public interface IEmailSender
{
    /// <summary>
    /// HU #11358 AC2 — nunca lanza por un fallo de transporte (ver catálogo de
    /// <see cref="EmailSendOutcome"/>): esos fallos siempre vuelven como
    /// <see cref="EmailSendResult"/> con <c>Success = false</c>. Solo se propaga una excepción
    /// ante un fallo genuinamente inesperado (bug) o la cancelación del propio
    /// <paramref name="cancellationToken"/>.
    /// </summary>
    Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken);
}
