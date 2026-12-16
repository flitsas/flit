using System.Net;
using Flit.Modules.Notificaciones;
using Flit.Modules.Security.Domain.Auth;
using Flit.Platform.Sdk;
using Flit.Platform.Sdk.Messaging;
using Flit.Tramites.Domain.Integration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Flit.Infrastructure.Messaging;

/// <summary>
/// HU #15122 — encola un trabajo <c>notificaciones.email.send</c> hacia
/// <c>operaciones@flitsas.com</c> cuando se crea una solicitud de devolución pendiente.
///
/// <para>
/// Usa <see cref="IPlatformOutbox.EnqueueJob"/> (mismo mecanismo que <c>CorreoPorBusEmailSender</c>)
/// para garantizar que el correo sale con el diseño FlitEmailLayout (Correos 2.0).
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
    ILogger<ReturnRequestNotificationEnqueuer> logger) : IReturnRequestNotifier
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

        var html = BuildHtml(evt);
        var trabajo = new TrabajoCorreo(
            Plantilla: TemplateKey,
            Canal: "flit_smtp",
            Destinatario: new TrabajoCorreo.Persona(destinatario, "Operaciones FLIT"),
            Asunto: $"Solicitud de devolución de estado — Trámite {evt.ReferenceNumber}",
            Html: html);

        // EnqueueJob encola el trabajo en la outbox del servicio; se confirma con el SaveChanges
        // del trámite (no necesita su propio commit porque el handler ya hizo SaveChanges).
        // Si la outbox falla, el caller (best-effort) lo captura y no revierte la solicitud.
        outbox.EnqueueJob(TrabajoCorreo.Tipo, 1, evt.TenantId, trabajo);

        return Task.CompletedTask;
    }

    private static string BuildHtml(ReturnRequestCreatedEvent evt)
    {
        var placa = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(evt.Placa) ? "—" : evt.Placa.ToUpperInvariant());
        var radicado = WebUtility.HtmlEncode(evt.ReferenceNumber);
        var estadoOrigen = WebUtility.HtmlEncode(evt.OriginState);
        var solicitante = WebUtility.HtmlEncode(evt.RequestedByName);
        var observaciones = WebUtility.HtmlEncode(evt.RequesterObservations);

        return $"""
                <!DOCTYPE html>
                <html lang="es">
                <head><meta charset="UTF-8" /><title>Solicitud de devolución</title></head>
                <body style="font-family:Arial,Helvetica,sans-serif;color:#162244;margin:0;padding:24px;">
                  <div style="max-width:600px;margin:0 auto;">
                    <div style="background:#2F6FED;padding:24px 32px;border-radius:8px 8px 0 0;">
                      <h1 style="color:#ffffff;margin:0;font-size:20px;">Solicitud de devolución de estado</h1>
                    </div>
                    <div style="background:#f9f9f9;padding:24px 32px;border:1px solid #e0e0e0;">
                      <p style="margin:0 0 16px;">Se ha registrado una nueva solicitud de devolución de estado:</p>
                      <table style="width:100%;border-collapse:collapse;" cellpadding="8">
                        <tr><td style="border:1px solid #cccccc;font-weight:bold;width:160px;">Radicado</td>
                            <td style="border:1px solid #cccccc;">{radicado}</td></tr>
                        <tr><td style="border:1px solid #cccccc;font-weight:bold;">Placa</td>
                            <td style="border:1px solid #cccccc;">{placa}</td></tr>
                        <tr><td style="border:1px solid #cccccc;font-weight:bold;">Estado actual</td>
                            <td style="border:1px solid #cccccc;">{estadoOrigen}</td></tr>
                        <tr><td style="border:1px solid #cccccc;font-weight:bold;">Solicitado por</td>
                            <td style="border:1px solid #cccccc;">{solicitante}</td></tr>
                        <tr><td style="border:1px solid #cccccc;font-weight:bold;">Observaciones</td>
                            <td style="border:1px solid #cccccc;">{observaciones}</td></tr>
                      </table>
                      <p style="margin:16px 0 0;font-size:13px;color:#666;">
                        Esta solicitud requiere decisión de un Super Admin en el sistema FLIT.
                      </p>
                    </div>
                    <div style="background:#f0f0f0;padding:12px 32px;border:1px solid #e0e0e0;border-top:none;
                                border-radius:0 0 8px 8px;font-size:12px;color:#888;">
                      FLIT — Plataforma de Trámites | <a href="mailto:soporte@flitsas.com"
                        style="color:#2F6FED;">soporte@flitsas.com</a>
                    </div>
                  </div>
                </body>
                </html>
                """;
    }
}

/// <summary>Configuración del destinatario de operaciones para notificaciones de trámites (HU #15122).</summary>
public sealed class TramitesNotificacionesSettings
{
    /// <summary>
    /// Correo del buzón de operaciones que recibe el aviso de devolución de estado.
    /// Valor esperado en producción: <c>operaciones@flitsas.com</c>.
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
