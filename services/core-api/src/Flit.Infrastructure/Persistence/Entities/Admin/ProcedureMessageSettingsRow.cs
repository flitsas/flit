namespace Flit.Infrastructure.Persistence.Entities.Admin;

/// <summary>
/// Fila única de <c>admin.procedure_message_settings</c> (Épica #14775, ADR-0091).
/// Global de plataforma: sin <c>TenantId</c>.
/// </summary>
internal sealed class ProcedureMessageSettingsRow
{
    public Guid Id { get; set; }

    public string SuperAdminEmailsJson { get; set; } = "[]";

    public int MaxCharacters { get; set; } = 1000;

    public long RowVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}
