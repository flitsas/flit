using Flit.Admin.Domain.Companies.Settings;
using Flit.Infrastructure.Messaging;
using Flit.Infrastructure.Notifications.Identity;
using Flit.Infrastructure.Notifications.Preview;
using Flit.Infrastructure.Notifications.Tramites;
using Flit.Modules.Security.Domain.Auth;
using Flit.Tramites.Domain.RevocationRequests;

namespace Flit.Infrastructure.Notifications;

/// <summary>Overlay de catálogo para el render de muestra de aprobado/rechazado.</summary>
public sealed record NotificationSampleProcedureType(string Name, bool EsTraspaso);

/// <summary>
/// Despacho único del render de muestra del banco de pruebas (plantillas + variante por canal
/// cuando aplica). Consumido por el endpoint de muestra y por el envío de prueba.
/// </summary>
public static class NotificationSampleRenderer
{
    /// <param name="theme">
    /// HU #12428/#12431 — tema a aplicar sobre la muestra (<c>?tenantId=</c> del endpoint de
    /// plantillas, o el borrador/publicado de <c>GET /company/branding/email-sample</c>). <c>null</c>
    /// o <see cref="EmailThemeKind.Flit"/> ⇒ la muestra sale exactamente igual que antes de esta
    /// historia. El canal Renting (TenantApi) NUNCA recibe tema de marca (mismo criterio que
    /// producción, AC8).
    /// </param>
    public static (string Subject, string Html) Render(
        string templateId,
        NotificationChannel channel,
        string? assetsBaseUrl = null,
        NotificationSampleProcedureType? procedureType = null,
        EmailTheme? theme = null)
    {
        var baseUrl = string.IsNullOrWhiteSpace(assetsBaseUrl)
            ? TramiteEmailPreviewSample.DefaultAssetsBaseUrl
            : assetsBaseUrl;
        var effectiveTheme = channel == NotificationChannel.TenantApi ? null : theme;

        return templateId switch
        {
            "security.invitation" => ToTuple(SecurityEmailPreviewSample.BuildInvitation(baseUrl, effectiveTheme)),
            "security.forgot-password" => ToTuple(SecurityEmailPreviewSample.BuildForgotPassword(assetsBaseUrl: baseUrl, theme: effectiveTheme)),
            "security.admin-reset-password" => ToTuple(SecurityEmailPreviewSample.BuildAdminResetPassword(baseUrl, effectiveTheme)),
            "security.welcome-registration" => ToTuple(SecurityEmailPreviewSample.BuildWelcomeRegistration(baseUrl, effectiveTheme)),
            "analytics.scheduled-report" => AnalyticsEmailPreviewSample.BuildScheduledReport(effectiveTheme, baseUrl),
            "analytics.alert" => AnalyticsEmailPreviewSample.BuildAlert(effectiveTheme, baseUrl),
            TramiteCambioEstadoEmailComposer.TemplateIdAprobado => ComposeTramiteCambio(
                TramiteEmailPreviewSample.SampleAprobado, channel, baseUrl, procedureType, effectiveTheme),
            TramiteCambioEstadoEmailComposer.TemplateIdRechazado => ComposeTramiteCambio(
                TramiteEmailPreviewSample.SampleRechazado, channel, baseUrl, procedureType, effectiveTheme),
            AsignacionPlacaEmailComposer.TemplateId => channel == NotificationChannel.TenantApi
                ? AsignacionPlacaEmailPreviewSample.BuildRenting(baseUrl)
                : AsignacionPlacaEmailPreviewSample.BuildFlit(baseUrl, effectiveTheme),
            RevocationRequestNotificationEnqueuer.TemplateKey => ComposeRevocationRequest(
                RevocationRequestEmailMilestone.Solicitada, channel, baseUrl, effectiveTheme),
            RevocationRequestNotificationEnqueuer.DecisionTemplateKeyAprobada => ComposeRevocationRequest(
                RevocationRequestEmailMilestone.Aprobada, channel, baseUrl, effectiveTheme),
            RevocationRequestNotificationEnqueuer.DecisionTemplateKeyRechazada => ComposeRevocationRequest(
                RevocationRequestEmailMilestone.Rechazada, channel, baseUrl, effectiveTheme),
            ManualCaptureEmailComposer.TemplateId => ManualCaptureEmailPreviewSample.Build(baseUrl, effectiveTheme),
            ManualCaptureEmailComposer.RejectionTemplateId => ManualCaptureRejectedEmailPreviewSample.Build(baseUrl, effectiveTheme),
            Flit.Infrastructure.IdentityRounds.IdentityRoundsAlertSender.TemplateKey => Flit.Infrastructure.IdentityRounds.IdentityRoundsAlertSender.Compose(
                new Flit.Tramites.Application.Identity.Rounds.IdentityRoundsAlertMessage(
                    Guid.Empty, Guid.Empty, null, "Trámite de ejemplo", "Persona de ejemplo", "CC", "0000000000",
                    "Imagen borrosa", 3, 3, "al_maximo", DateTimeOffset.UnixEpoch),
                "http://localhost:3000", // vista previa: enlace al frontend local (no es la base de imágenes)
                effectiveTheme ?? Flit.Modules.Security.Domain.Auth.EmailTheme.Flit,
                baseUrl),
            Flit.Infrastructure.MandatarioIdentidadAvisos.MandatarioIdentidadAvisoEmailComposer.TemplateId =>
                Flit.Infrastructure.MandatarioIdentidadAvisos.MandatarioIdentidadAvisoEmailComposer.Compose(
                    "Persona de ejemplo", new DateOnly(2026, 12, 15), 3, baseUrl, effectiveTheme),
            // Épica #14775 (HU 2.2) — aviso del muro. Hacia OT y Super Admin sale como plataforma (tema FLIT); HU #15075:
            // hacia la empresa gestora sale con su marca, así que la muestra aplica el tema recibido y, con marca, usa
            // el caso del gestor (el organismo le escribe en el hilo Gestor ↔ Organismo).
            ReturnRequestNotificationEnqueuer.TemplateKey =>
                ReturnRequestEmailComposer.ComposeSample(baseUrl),
            Flit.Infrastructure.ProcedureMessages.ProcedureMessageEmailComposer.TemplateId =>
                Flit.Infrastructure.ProcedureMessages.ProcedureMessageEmailComposer.Compose(
                    effectiveTheme is { IsBrand: true } ? MuroMensajeSampleGestor : MuroMensajeSamplePlataforma,
                    "http://localhost:3000", // vista previa: enlace al frontend local (no es la base de imágenes)
                    effectiveTheme ?? EmailTheme.Flit),
            _ => throw new InvalidOperationException(
                $"El catálogo resolvió el id '{templateId}' pero no hay muestra registrada para él."),
        };
    }

    private static readonly Flit.Infrastructure.ProcedureMessages.ProcedureMessageEmailContext MuroMensajeSamplePlataforma = new(
        Guid.Empty, Guid.Empty, "RAD-EJEMPLO-0001", "AAA000", null, null, "Organismo de ejemplo",
        Flit.Tramites.Domain.ProcedureMessages.ProcedureMessageAuthorSide.SuperAdmin, "Persona de ejemplo",
        Flit.Tramites.Domain.ProcedureMessages.ProcedureMessageAuthorSide.Ot,
        "Mensaje de ejemplo del muro del trámite.", DateTimeOffset.UnixEpoch,
        Flit.Tramites.Domain.ProcedureMessages.ProcedureMessageThread.OrganismoPlataforma);

    private static readonly Flit.Infrastructure.ProcedureMessages.ProcedureMessageEmailContext MuroMensajeSampleGestor =
        MuroMensajeSamplePlataforma with
        {
            AuthorSide = Flit.Tramites.Domain.ProcedureMessages.ProcedureMessageAuthorSide.Ot,
            RecipientSide = Flit.Tramites.Domain.ProcedureMessages.ProcedureMessageAuthorSide.Gestor,
            Thread = Flit.Tramites.Domain.ProcedureMessages.ProcedureMessageThread.GestorOrganismo,
            AuthorEntityName = "Organismo de ejemplo",
        };

    private static (string Subject, string Html) ComposeTramiteCambio(
        TramiteCambioEstadoEmailModel sample,
        NotificationChannel channel,
        string baseUrl,
        NotificationSampleProcedureType? procedureType,
        EmailTheme? theme)
    {
        var model = procedureType is null
            ? sample
            : TramiteEmailPreviewSample.OverlayProcedureType(
                sample, procedureType.Name, procedureType.EsTraspaso);

        return channel == NotificationChannel.TenantApi
            ? TramiteCambioEstadoEmailComposer.ComposeRenting(model, baseUrl)
            : TramiteCambioEstadoEmailComposer.ComposeFlit(model, baseUrl, theme);
    }

    private static (string Subject, string Html) ComposeRevocationRequest(
        string milestone, NotificationChannel channel, string baseUrl, EmailTheme? theme) =>
        channel == NotificationChannel.TenantApi
            ? RevocationRequestEmailPreviewSample.BuildRenting(milestone, baseUrl)
            : RevocationRequestEmailPreviewSample.BuildFlit(milestone, baseUrl, theme);

    private static (string Subject, string Html) ToTuple(
        Flit.Modules.Security.Application.Auth.ComposedEmail email) =>
        (email.Subject, email.HtmlBody);
}
