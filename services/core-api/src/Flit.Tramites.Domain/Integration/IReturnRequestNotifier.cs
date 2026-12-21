namespace Flit.Tramites.Domain.Integration;

/// <summary>
/// HU #15122 — evento de notificación cuando se crea una solicitud de devolución pendiente.
/// Solo se notifica cuando la solicitud queda en estado <c>pendiente</c>.
/// </summary>
/// <param name="ProcedureInstanceId">Trámite sobre el que se solicita la devolución.</param>
/// <param name="TenantId">Empresa propietaria del trámite.</param>
/// <param name="ReturnRequestId">Id de la solicitud de devolución creada.</param>
/// <param name="RequestedByName">Nombre del usuario que solicitó (para el cuerpo del correo).</param>
/// <param name="Placa">Placa del trámite (para el cuerpo del correo).</param>
/// <param name="ReferenceNumber">Radicado del trámite (para el cuerpo del correo).</param>
/// <param name="OriginState">Estado desde el que se solicita la devolución (<c>aprobado</c>|<c>asignado</c>).</param>
/// <param name="RequesterObservations">Observaciones del organismo (para el cuerpo del correo).</param>
/// <param name="TransitOfficeId">Organismo del trámite. Con él, el correo enlaza la bandeja que abre la ficha.</param>
public sealed record ReturnRequestCreatedEvent(
    Guid ProcedureInstanceId,
    Guid TenantId,
    Guid ReturnRequestId,
    string RequestedByName,
    string Placa,
    string ReferenceNumber,
    string OriginState,
    string RequesterObservations,
    Guid? TransitOfficeId = null);

/// <summary>
/// Puerto de notificación del sub-flujo de devolución de estado (HU #15122).
/// El impl encola un trabajo <c>notificaciones.email.send</c> hacia
/// <c>soporte@flitsas.com</c> (best-effort: su fallo no revierte la solicitud).
/// </summary>
public interface IReturnRequestNotifier
{
    Task NotifyCreatedAsync(ReturnRequestCreatedEvent evt, CancellationToken ct = default);
}
