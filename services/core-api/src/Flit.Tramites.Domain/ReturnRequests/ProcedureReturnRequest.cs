namespace Flit.Tramites.Domain.ReturnRequests;

/// <summary>
/// Estados de <see cref="ProcedureReturnRequest"/> (tabla <c>tramites.procedure_return_requests</c>,
/// HU #15120). Reflejan el CHECK de BD (<c>ck_procedure_return_requests_status</c>).
/// </summary>
public static class ProcedureReturnRequestStatus
{
    /// <summary>Solicitud recién creada; en manos del organismo de tránsito.</summary>
    public const string Pendiente = "pendiente";

    /// <summary>Decisión final: el organismo aprobó la devolución.</summary>
    public const string Aprobada = "aprobada";

    /// <summary>Decisión final: el organismo rechazó la devolución. NO habilita segundo intento (AC2/AC3).</summary>
    public const string Rechazada = "rechazada";
}

/// <summary>
/// HU #15120 — solicitud de devolución del estado de un trámite (a Aprobado o Asignado).
/// Una única fila por trámite, para siempre — el índice único
/// <c>uq_procedure_return_requests_per_instance</c> garantiza esto sin importar el estado
/// (a diferencia de las revocatorias, aquí no hay reintentos: pendiente → aprobada/rechazada,
/// y ni un rechazado puede pedir otra devolución). Ortogonal a TramiteEstado/TramiteStateMachine:
/// el trámite no cambia de estado en esta HU — eso es de otras HUs. Mapea la tabla creada por
/// la migración SQL cruda (DDL <c>189-HU15120-procedure-return-requests.sql</c>).
/// </summary>
public sealed class ProcedureReturnRequest
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid ProcedureInstanceId { get; set; }

    /// <summary>
    /// Estado del trámite desde el que se solicita la devolución: 'aprobado' o 'asignado'.
    /// Capturado al crear la solicitud para que la decisión posterior conozca el contexto sin
    /// necesidad de volver a consultar procedure_instances.
    /// </summary>
    public string OriginState { get; set; } = string.Empty;

    /// <summary>Estado del ciclo de vida de la solicitud de devolución (pendiente → aprobada/rechazada).</summary>
    public string Status { get; set; } = ProcedureReturnRequestStatus.Pendiente;

    /// <summary>Observaciones del solicitante que justifican la devolución (AC1).</summary>
    public string RequesterObservations { get; set; } = string.Empty;

    /// <summary>Nombre del usuario que creó la solicitud (denormalizado para trazabilidad sin JOIN).</summary>
    public string RequestedByName { get; set; } = string.Empty;

    /// <summary>Momento en que se creó la solicitud (AC1).</summary>
    public DateTimeOffset RequestedAt { get; set; }

    /// <summary>Observaciones de la decisión (nullable hasta que haya decisión).</summary>
    public string? DecisionObservations { get; set; }

    /// <summary>Nombre del decisor (nullable hasta que haya decisión).</summary>
    public string? DecidedByName { get; set; }

    /// <summary>Momento de la decisión (nullable hasta que haya decisión).</summary>
    public DateTimeOffset? DecidedAt { get; set; }

    /// <summary>Control de concurrencia optimista (checklist §A5, §B8).</summary>
    public long RowVersion { get; set; }
}
