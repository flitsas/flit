namespace Flit.Infrastructure.Persistence.Entities.Tramites;

/// <summary>
/// Fila de <c>tramites.procedure_message_email_dispatches</c> (Épica #14775, ADR-0091).
/// Cola/outbox de avisos por correo con <c>UNIQUE(message_id)</c> y reintento con backoff.
/// </summary>
internal sealed class ProcedureMessageEmailDispatchRow
{
    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    public Guid MessageId { get; set; }

    public Guid ProcedureInstanceId { get; set; }

    public string RecipientSide { get; set; } = string.Empty;

    public string RecipientsJson { get; set; } = "[]";

    public string Status { get; set; } = string.Empty;

    public string? FailureReason { get; set; }

    public int Attempts { get; set; }

    public DateTimeOffset? NextAttemptAt { get; set; }

    public DateTimeOffset? LeaseUntil { get; set; }

    public DateTimeOffset? DispatchedAt { get; set; }

    public long RowVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }

    public Guid? DeletedBy { get; set; }
}
