namespace Flit.Tramites.Domain.ReturnRequests;

/// <summary>
/// Estados de la solicitud de devolución de estado (HU #15121–#15123).
/// Una sola fila por <c>ProcedureInstanceId</c>, para siempre.
/// </summary>
public static class ProcedureReturnRequestStatus
{
    /// <summary>Solicitud recién creada; pendiente de decisión del super admin.</summary>
    public const string Pendiente = "pendiente";

    /// <summary>Decisión final: super admin aprobó la devolución.</summary>
    public const string Aprobada = "aprobada";

    /// <summary>Decisión final: super admin rechazó la devolución. No se puede crear otra.</summary>
    public const string Rechazada = "rechazada";
}

/// <summary>
/// HU #15121–#15123 — solicitud de devolución del estado de un trámite
/// (Feature "devolver estado"). Una fila por trámite, definitiva: un rechazo
/// NO habilita otro intento (a diferencia de la revocatoria, ADR-0022).
///
/// <para>
/// No es <see cref="Flit.Tramites.Domain.RevocationRequests.ProcedureRevocationRequest"/>:
/// ese sub-flujo devuelve a <c>revocado</c>; este devuelve a
/// <c>entregado</c> (desde <c>aprobado</c>) o a <c>preasignacion</c>
/// (desde <c>asignado</c>) y lo decide el super admin, no el OT.
/// </para>
/// </summary>
public sealed class ProcedureReturnRequest
{
    public Guid Id { get; set; }
    public Guid ProcedureInstanceId { get; set; }
    public Guid TenantId { get; set; }

    /// <summary>
    /// Estado del trámite al crear la solicitud — <c>aprobado</c> | <c>asignado</c>.
    /// Determina el destino de la transición si se aprueba.
    /// </summary>
    public string OriginState { get; set; } = string.Empty;

    /// <summary>pendiente | aprobada | rechazada — ver <see cref="ProcedureReturnRequestStatus"/>.</summary>
    public string Status { get; set; } = ProcedureReturnRequestStatus.Pendiente;

    /// <summary>Observaciones del organismo al solicitar la devolución. Obligatorias, sin espacios vacíos.</summary>
    public string RequesterObservations { get; set; } = string.Empty;

    /// <summary>Nombre visible de quien solicitó (del evento de bitácora <c>createdByName</c>).</summary>
    public string RequestedByName { get; set; } = string.Empty;

    public DateTimeOffset RequestedAt { get; set; }

    /// <summary>Observaciones del super admin al decidir. Obligatorias al aprobar o rechazar.</summary>
    public string? DecisionObservations { get; set; }

    /// <summary>Nombre visible del super admin que decidió.</summary>
    public string? DecidedByName { get; set; }

    public DateTimeOffset? DecidedAt { get; set; }

    /// <summary>Versión de concurrencia optimista (token de fila, igual que <c>procedure_instances</c>).</summary>
    public long RowVersion { get; set; }
}
