using Flit.Infrastructure.Notifications;
using Flit.Infrastructure.Notifications.Theme;
using Flit.Infrastructure.Notifications.Tramites;
using Flit.Modules.Notificaciones;
using Flit.Platform.Sdk.Messaging;
using Flit.Tramites.Domain.Integration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Flit.Infrastructure.Messaging;

/// <summary>
/// HU #15122 — encola un trabajo <c>notificaciones.email.send</c> hacia
/// <c>soporte@flitsas.com</c> cuando se crea una solicitud de devolución pendiente.
///
/// <para>
/// Usa <see cref="IPlatformOutbox.EnqueueJob"/> (mismo mecanismo que <c>CorreoPorBusEmailSender</c>)
/// y <see cref="ReturnRequestEmailComposer"/> para que el correo salga con FlitEmailLayout (Correos 2.0)
/// y aparezca en el banco de plantillas.
/// El destino se declara en <see cref="TramitesNotificacionesSettings.OperacionesEmail"/>
/// (appsettings, clave <c>Tramites:Notificaciones:OperacionesEmail</c>).
/// </para>
///
/// <para>
/// No es best-effort interno: quien llama al notifier debe envolver en <c>try/catch</c>
/// (ver <c>SubmitReturnRequestHandler</c>).
/// </para>
/// </summary>
internal sealed class ReturnRequestNotificationEnqueuer(
    IPlatformOutbox outbox,
    IOptions<TramitesNotificacionesSettings> settings,
    ILogger<ReturnRequestNotificationEnqueuer> logger,
    IOptions<NotificationEmailAssetsOptions>? emailAssets = null,
    EmailThemePublicBrandingOptions? branding = null) : IReturnRequestNotifier
{
    public const string TemplateKey = "tramites.devolucion-solicitada";

    public Task NotifyCreatedAsync(ReturnRequestCreatedEvent evt, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(evt);

        var destinatario = settings.Value.OperacionesEmail;
        if (string.IsNullOrWhiteSpace(destinatario))
        {
            ReturnRequestNotificationLog.OperacionesEmailNotConfigured(logger);
            return Task.CompletedTask;
        }

        var enlace = ReturnRequestEmailComposer.EnlaceDelTramite(
            branding?.PublicBaseUrl, evt.ProcedureInstanceId, evt.TransitOfficeId);
        var (asunto, html) = ReturnRequestEmailComposer.Compose(
            new ReturnRequestEmailModel(
                evt.ReferenceNumber,
                evt.Placa,
                evt.OriginState,
                evt.RequestedByName,
                evt.RequesterObservations,
                enlace),
            emailAssets?.Value.BaseUrl);
        var trabajo = new TrabajoCorreo(
            Plantilla: TemplateKey,
            Canal: "flit_smtp",
            Destinatario: new TrabajoCorreo.Persona(destinatario, "Operaciones FLIT"),
            Asunto: asunto,
            Html: html);

        // EnqueueJob deja el trabajo en la outbox. El handler guarda después, en el mismo
        // SaveChanges de la solicitud. Si armar el aviso falla, el caller no revierte el pedido.
        outbox.EnqueueJob(TrabajoCorreo.Tipo, 1, evt.TenantId, trabajo);

        return Task.CompletedTask;
    }
}

/// <summary>Configuración del destinatario de operaciones para notificaciones de trámites (HU #15122).</summary>
public sealed class TramitesNotificacionesSettings
{
    /// <summary>
    /// Correo del buzón de soporte que recibe el aviso de devolución de estado.
    /// Valor esperado en producción: <c>soporte@flitsas.com</c>.
    /// Si está vacío o no está configurado, la notificación se omite con advertencia.
    /// Clave appsettings: <c>Tramites:Notificaciones:OperacionesEmail</c>.
    /// </summary>
    public string OperacionesEmail { get; set; } = string.Empty;
}

internal static partial class ReturnRequestNotificationLog
{
    [LoggerMessage(Level = LogLevel.Warning,
        Message = "ReturnRequestNotificationEnqueuer: 'Tramites:Notificaciones:OperacionesEmail' no está configurado. El correo de devolución de estado no se enviará.")]
    public static partial void OperacionesEmailNotConfigured(ILogger logger);
}
