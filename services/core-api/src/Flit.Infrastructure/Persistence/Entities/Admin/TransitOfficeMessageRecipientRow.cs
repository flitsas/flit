namespace Flit.Infrastructure.Persistence.Entities.Admin;

/// <summary>
/// Fila de <c>admin.transit_office_message_recipients</c> (Épica #14775, ADR-0091).
/// Correos de notificación del muro de mensajes por organismo de tránsito.
/// </summary>
internal sealed class TransitOfficeMessageRecipientRow
{
    public Guid Id { get; set; }

    public Guid TransitOfficeId { get; set; }

    public string EmailsJson { get; set; } = "[]";

    public long RowVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}
