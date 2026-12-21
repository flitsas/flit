namespace Flit.Infrastructure.Notifications.Catalog;

/// <summary>
/// Catálogo enumerable de las plantillas de correo de la plataforma (HU #11353, Feature #11347).
/// </summary>
/// <remarks>
/// <para>
/// Vive en <c>Flit.Infrastructure</c> por decisión de Líder Técnico (no reabrir): es el único
/// proyecto que ve las plantillas — <c>Flit.Admin.Application</c> no referencia ni a
/// <c>Security.Application</c> ni a <c>Analytics.Application</c>, y
/// <c>SchedulerEmailComposer</c> es <c>internal</c>. El corte fija la DIRECCIÓN de la
/// dependencia, no la ubicación: este catálogo CONSUME a los composers de cada módulo; ningún
/// composer ni handler consume a este catálogo.
/// </para>
/// <para>
/// AC4 (alta sin tocar consumidores): registrar una plantilla nueva es agregar UNA entrada al
/// arreglo <see cref="All"/> — <see cref="TryResolve(string, out NotificationTemplateDescriptor)"/> y
/// cualquier código de la pareja (plantilla, canal) siguen intactos.
/// </para>
/// </remarks>
public static class NotificationTemplateCatalog
{
    /// <summary>
    /// AC3 — ids ESTABLES, literales escritos a mano. Nunca <c>nameof</c>/<c>typeof(...).Name</c>:
    /// renombrar <c>InvitationEmailTemplate</c> a otra cosa no cambia <c>"security.invitation"</c>.
    /// </summary>
    private static class TemplateIds
    {
        public const string Invitation = "security.invitation";
        public const string ForgotPassword = "security.forgot-password";
        public const string AdminResetPassword = "security.admin-reset-password";
        public const string WelcomeRegistration = "security.welcome-registration";
        public const string ScheduledReport = "analytics.scheduled-report";
        public const string Alert = "analytics.alert";
        public const string TramiteRechazado = "tramites.rechazado";
        public const string TramiteAprobado = "tramites.aprobado";
        public const string AsignacionPlaca = "tramites.asignacion-placa";

        // HU #12579 (Feature #12565) — mismos literales que
        // RevocationRequestNotificationEnqueuer.TemplateKey / DecisionTemplateKeyAprobada /
        // DecisionTemplateKeyRechazada (Flit.Infrastructure.Messaging), escritos a mano aquí por la
        // misma regla del AC3 de arriba: nunca nameof/typeof.
        public const string RevocatoriaSolicitada = "tramites.revocatoria-solicitada";
        public const string RevocatoriaAprobada = "tramites.revocatoria-aprobada";
        public const string RevocatoriaRechazada = "tramites.revocatoria-rechazada";

        // HU #13287 (Feature #13280, Épica #13202) — mismo literal que ManualCaptureEmailComposer.TemplateId
        // (Flit.Infrastructure), escrito a mano aquí por la regla del AC3: nunca nameof/typeof.
        public const string IdentidadCapturaManual = "identidad.captura-manual";

        // HU #13299 (Feature #13282, Épica #13202) — mismo literal que ManualCaptureEmailComposer.RejectionTemplateId (también a mano).
        public const string IdentidadCapturaManualRechazo = "identidad.captura-manual-rechazo";

        // Feature #14684 — mismo literal que IdentityRoundsAlertSender.TemplateKey (escrito a mano por la regla del AC3).
        public const string IdentidadAlertaRondasAgotadas = "identidad.alerta-rondas-agotadas";

        // HU #14790 (Feature #14787) — mismo literal que MandatarioIdentidadAvisoEmailComposer.TemplateId (a mano, regla AC3).
        public const string IdentidadAvisoVencimientoMandatario = "identidad.aviso-vencimiento-mandatario";

        // Épica #14775 (HU 2.2) — mismo literal que ProcedureMessageEmailComposer.TemplateId (a mano, regla AC3).
        public const string TramitesMuroMensaje = "tramites.muro-mensaje";

        // HU #15122 — mismo literal que ReturnRequestNotificationEnqueuer.TemplateKey (a mano, regla AC3).
        public const string DevolucionSolicitada = "tramites.devolucion-solicitada";
    }

    /// <summary>
    /// Catálogo enumerable. Invitación declara DOS disparadores que comparten la plantilla.
    /// </summary>
    public static IReadOnlyList<NotificationTemplateDescriptor> All { get; } =
    [
        new NotificationTemplateDescriptor(
            TemplateIds.Invitation,
            "Invitación a la plataforma",
            NotificationModule.Security,
            [NotificationTrigger.CreateInvitation, NotificationTrigger.ResendInvitation]),
        new NotificationTemplateDescriptor(
            TemplateIds.ForgotPassword,
            "Recuperación de contraseña",
            NotificationModule.Security,
            [NotificationTrigger.ForgotPassword]),
        new NotificationTemplateDescriptor(
            TemplateIds.AdminResetPassword,
            "Reset administrativo de contraseña",
            NotificationModule.Security,
            [NotificationTrigger.AdminResetPassword]),
        new NotificationTemplateDescriptor(
            TemplateIds.WelcomeRegistration,
            "Gracias por registrarte",
            NotificationModule.Security,
            [NotificationTrigger.WelcomeRegistration]),
        new NotificationTemplateDescriptor(
            TemplateIds.ScheduledReport,
            "Informe programado",
            NotificationModule.Analytics,
            [NotificationTrigger.ScheduledReport]),
        new NotificationTemplateDescriptor(
            TemplateIds.Alert,
            "Alerta de analítica",
            NotificationModule.Analytics,
            [NotificationTrigger.Alert]),
        new NotificationTemplateDescriptor(
            TemplateIds.TramiteAprobado,
            "Trámite Aprobado",
            NotificationModule.Tramites,
            [NotificationTrigger.ProcedureStatusChanged]),
        new NotificationTemplateDescriptor(
            TemplateIds.TramiteRechazado,
            "Trámite Rechazado",
            NotificationModule.Tramites,
            [NotificationTrigger.ProcedureStatusChanged]),
        new NotificationTemplateDescriptor(
            TemplateIds.AsignacionPlaca,
            "Asignación placa",
            NotificationModule.Tramites,
            [NotificationTrigger.PlateAssigned]),
        new NotificationTemplateDescriptor(
            TemplateIds.RevocatoriaSolicitada,
            "Revocatoria solicitada",
            NotificationModule.Tramites,
            [NotificationTrigger.RevocationRequestSolicitada]),
        new NotificationTemplateDescriptor(
            TemplateIds.RevocatoriaAprobada,
            "Revocatoria aprobada",
            NotificationModule.Tramites,
            [NotificationTrigger.RevocationRequestAprobada]),
        new NotificationTemplateDescriptor(
            TemplateIds.RevocatoriaRechazada,
            "Revocatoria rechazada",
            NotificationModule.Tramites,
            [NotificationTrigger.RevocationRequestRechazada]),
        new NotificationTemplateDescriptor(
            TemplateIds.IdentidadCapturaManual,
            "Identidad: enlace de captura manual",
            NotificationModule.Identidad,
            [NotificationTrigger.ManualCaptureLinkIssued]),
        new NotificationTemplateDescriptor(
            TemplateIds.IdentidadCapturaManualRechazo,
            "Identidad: correo de rechazo de captura manual",
            NotificationModule.Identidad,
            [NotificationTrigger.ManualCaptureRejected]),
        new NotificationTemplateDescriptor(
            TemplateIds.IdentidadAlertaRondasAgotadas,
            "Identidad: alerta de rondas agotadas a operación",
            NotificationModule.Identidad,
            [NotificationTrigger.IdentityRoundsExhausted]),
        new NotificationTemplateDescriptor(
            TemplateIds.IdentidadAvisoVencimientoMandatario,
            "Identidad: aviso de vencimiento al mandatario",
            NotificationModule.Identidad,
            [NotificationTrigger.MandatarioIdentityExpiryNotice]),
        new NotificationTemplateDescriptor(
            TemplateIds.TramitesMuroMensaje,
            "Trámites: nuevo mensaje en muro OT - SuperAdmin",
            NotificationModule.Tramites,
            [NotificationTrigger.ProcedureMessagePublished]),
        new NotificationTemplateDescriptor(
            TemplateIds.DevolucionSolicitada,
            "Devolución de estado solicitada",
            NotificationModule.Tramites,
            [NotificationTrigger.ReturnRequestSolicitada]),
    ];

    /// <summary>
    /// AC5 — resuelve por id; sin plantilla por defecto. <c>false</c> si el id no corresponde a
    /// ninguna entrada del catálogo.
    /// </summary>
    public static bool TryResolve(string templateId, out NotificationTemplateDescriptor descriptor)
    {
        foreach (var entry in All)
        {
            if (string.Equals(entry.Id, templateId, StringComparison.Ordinal))
            {
                descriptor = entry;
                return true;
            }
        }

        descriptor = null!;
        return false;
    }

    /// <summary>
    /// Resuelve por la pareja (plantilla, canal). El canal es genérico — ver
    /// <see cref="NotificationTemplateKey{TChannel}"/> — y NUNCA se inspecciona aquí: no existe
    /// lista fija por canal, así que dar de alta un canal nuevo no toca este método. Sin
    /// plantilla por defecto (AC5): igual que <see cref="TryResolve(string, out NotificationTemplateDescriptor)"/>.
    /// </summary>
    public static bool TryResolve<TChannel>(
        NotificationTemplateKey<TChannel> key, out NotificationTemplateDescriptor descriptor) =>
        TryResolve(key.TemplateId, out descriptor);
}
