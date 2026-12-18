namespace Flit.Tramites.Domain.ReturnRequests;

/// <summary>
/// Estados de <see cref="ProcedureReturnRequest"/> (tabla <c>tramites.procedure_return_requests</c>,
/// HU #15120). Reflejan el CHECK de BD (<c>ck_procedure_return_requests_status</c>).
/// </summary>
public static class ProcedureReturnRequestStatus
{
    /// <summary>Solicitud recién creada; pendiente de decisión del super admin.</summary>
    public const string Pendiente = "pendiente";

    /// <summary>Decisión final: el super admin aprobó la devolución.</summary>
    public const string Aprobada = "aprobada";

    /// <summary>Decisión final: el super admin rechazó la devolución. No habilita un segundo intento.</summary>
    public const string Rechazada = "rechazada";
}

/// <summary>
/// HU #15120–#15123 — solicitud de devolución del estado de un trámite (Aprobado o Asignado).
/// Una única fila por trámite, para siempre: el índice único
/// <c>uq_procedure_return_requests_per_instance</c> lo garantiza sin importar el estado.
/// Un rechazo no habilita otro intento. Lo decide el super admin.
/// </summary>
public sealed class ProcedureReturnRequest
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid ProcedureInstanceId { get; set; }

    /// <summary>Estado del trámite al crear la solicitud: <c>aprobado</c> o <c>asignado</c>.</summary>
    public string OriginState { get; set; } = string.Empty;

    /// <summary>pendiente | aprobada | rechazada.</summary>
    public string Status { get; set; } = ProcedureReturnRequestStatus.Pendiente;

    /// <summary>Observaciones del organismo. Obligatorias.</summary>
    public string RequesterObservations { get; set; } = string.Empty;

    /// <summary>Nombre de quien solicitó.</summary>
    public string RequestedByName { get; set; } = string.Empty;

    public DateTimeOffset RequestedAt { get; set; }

    /// <summary>Observaciones del super admin. Obligatorias al decidir.</summary>
    public string? DecisionObservations { get; set; }

    /// <summary>Nombre del super admin que decidió.</summary>
    public string? DecidedByName { get; set; }

    public DateTimeOffset? DecidedAt { get; set; }

    /// <summary>Control de concurrencia optimista.</summary>
    public long RowVersion { get; set; }
}
