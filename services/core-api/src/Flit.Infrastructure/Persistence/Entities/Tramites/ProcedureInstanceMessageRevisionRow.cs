namespace Flit.Infrastructure.Persistence.Entities.Tramites;

/// <summary>
/// Fila append-only de <c>tramites.procedure_instance_message_revisions</c> (Épica #14775, ADR-0091).
/// Conserva cada texto previo y su marca de tiempo cuando el autor edita un mensaje.
/// </summary>
internal sealed class ProcedureInstanceMessageRevisionRow
{
    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    public Guid MessageId { get; set; }

    public int RevisionNumber { get; set; }

    public string PreviousBody { get; set; } = string.Empty;

    public DateTimeOffset PreviousRecordedAt { get; set; }

    public DateTimeOffset EditedAt { get; set; }

    public Guid EditedBy { get; set; }

    public long RowVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }

    public Guid? DeletedBy { get; set; }
}
