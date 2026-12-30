namespace Flit.Admin.Application.Auditing;

/// <summary>
/// Vocabulario estable de la auditoría de configuración y administrativa/seguridad (RNF01,
/// ADR-0024; HU #10678). Centraliza los valores de <c>result</c>, <c>operation</c> y
/// <c>module</c> que persisten en <c>admin.tenant_config_audit_logs</c> para que writers de
/// éxito, writer de fallo, <c>IAdminAuditWriter</c> y el filtro de la API usen exactamente
/// las mismas cadenas.
/// </summary>
public static class AuditVocabulary
{
    /// <summary>Desenlace de la operación auditada.</summary>
    public static class Results
    {
        public const string Success = "success";
        public const string Failure = "failure";
    }

    /// <summary>Verbo explícito de la operación auditada.</summary>
    public static class Operations
    {
        public const string Create = "create";
        public const string Update = "update";
        public const string Delete = "delete";

        // HU #10678 — operaciones administrativas y de seguridad transversales.
        public const string AssignRole = "assign_role";
        public const string RevokeRole = "revoke_role";
        public const string Suspend = "suspend";
        public const string Unsuspend = "unsuspend";
        public const string Invite = "invite";

        // Feature #14420 (ADR-0077) — invitación masiva por Excel: UNA fila resumen por carga confirmada (conteos en NewValue).
        public const string BulkInvite = "bulk_invite";
        public const string ResendInvite = "resend_invite";
        public const string ReactivateInvite = "reactivate_invite";
        public const string DeleteUser = "delete_user";
        public const string Login = "login";
        public const string LoginFailed = "login_failed";
        public const string Logout = "logout";
        public const string ForgotPassword = "forgot_password";
        public const string ResetPassword = "reset_password";
        public const string ChangePassword = "change_password";
        public const string AdminResetPassword = "admin_reset_password";
        public const string ActivateAccount = "activate_account";

        // HU #11320 — documentos personalizados por compañía (Feature #11309, ADR-0042): las
        // cuatro operaciones auditadas también a nivel de aplicación (el trigger de BD sobre
        // admin.company_personalized_documents cubre la fila, esto cubre actor + resultado).
        public const string Confirm = "confirm";
        public const string Activate = "activate";
        public const string Deactivate = "deactivate";

        // Epic #12543 — aceptación de Términos y Condiciones antes de crear un trámite.
        public const string AcceptTerms = "accept_terms";

        // HU #13138 (Feature #13115) — ciclo de vida de los mandatarios. La baja reutiliza
        // <see cref="Deactivate"/> y la eliminación <see cref="Delete"/>.
        public const string Reactivate = "reactivate";
        public const string RemoveDefault = "remove_default";
        public const string ReassignProcedure = "reassign_procedure";

        // Epic #13316 (HU #13357) — mensajes muertos de Notificaciones.
        public const string RetryDeadLetter = "retry_dead_letter";
        public const string DiscardDeadLetter = "discard_dead_letter";

        // Feature #13508 (HU #13510) — failover automático de proveedor IA.
        public const string Failover = "failover_auto";

        /// <summary>Regreso automático al proveedor IA principal (<c>auto_return_to_primary</c>).</summary>
        public const string AutoReturn = "auto_return";

        // Épica #15203 (HU #15310) — simulación de una cotización: queda antes de consultar a los proveedores.
        public const string Simulate = "simulate";
    }

    /// <summary>Categoría transversal de la operación auditada (HU #10678).</summary>
    public static class Modules
    {
        public const string Users = "users";
        public const string Roles = "roles";
        public const string Permissions = "permissions";
        public const string Authentication = "authentication";
        public const string Security = "security";
        public const string Config = "config";

        // HU #11320 — documentos personalizados por compañía (Feature #11309).
        public const string Companies = "companies";

        // HU #11366 — buzón de pruebas de notificaciones (Feature #11349).
        public const string Notifications = "notifications";

        // Epic #12543 — aceptación de T&C al crear trámite (reflejo del registro de evidencia).
        public const string Tramites = "tramites";

        // HU #13138 — baja, reactivación, eliminación, retiro de default y reasignación de mandatarios.
        public const string Mandatarios = "mandatarios";
    }
}
