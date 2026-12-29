namespace Flit.Infrastructure.Persistence.Entities.Admin;

/// <summary>HU #15263 — compañía asignada al Mandatario de FLIT (DDL 228). La baja conserva la fila.</summary>
public sealed class FlitMandataryAssignment
{
    public Guid Id { get; set; }

    public Guid CompanyTenantId { get; set; }

    public Guid MandateSignerId { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTimeOffset AssignedAt { get; set; }

    public Guid? AssignedBy { get; set; }

    public DateTimeOffset? RemovedAt { get; set; }

    public Guid? RemovedBy { get; set; }
}
