namespace Flit.Infrastructure.Persistence.Entities.Tramites;

/// <summary>
/// Fila de <c>tramites.procedure_instance_messages</c> (Épica #14775, ADR-0091).
/// Mensaje del muro anclado a un trámite radicado entre organismo de tránsito y Super Admin.
/// </summary>
internal sealed class ProcedureInstanceMessageRow
{
    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    public Guid ProcedureInstanceId { get; set; }

    public Guid TransitOfficeId { get; set; }

    public string AuthorSide { get; set; } = string.Empty;

    public Guid AuthorUserId { get; set; }

    public string AuthorDisplayName { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public bool IsEdited { get; set; }

    public DateTimeOffset? EditedAt { get; set; }

    public long RowVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }

    public Guid? DeletedBy { get; set; }
}
