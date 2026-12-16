using System.Text.Json;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.ReturnRequests;
using Flit.Tramites.Domain.Tramites.Estados;

namespace Flit.Tramites.Application.UseCases.ReturnRequests;

/// <summary>Decisiones válidas para <see cref="DecideReturnRequestCommand.Decision"/>.</summary>
public static class ReturnRequestDecision
{
    public const string Aprobar = "aprobar";
    public const string Rechazar = "rechazar";
}

/// <summary>Orden de decisión del super admin (HU #15123).</summary>
public sealed record DecideReturnRequestCommand(
    Guid ProcedureInstanceId,
    Guid TenantId,
    string Decision,
    string? DecisionObservations,
    Guid? DecidedByUserId,
    string DecidedByName);

/// <summary>Resultado de la decisión (HU #15123).</summary>
public sealed record DecideReturnRequestResult(
    Guid ReturnRequestId,
    string FinalStatus,
    string? NewTramiteStatus);

/// <summary>
/// «Decidir la devolución» (HU #15123): super admin aprueba o rechaza la solicitud pendiente.
///
/// <para>
/// <b>Aprobar un trámite <c>Aprobado</c></b> → pasa a <c>Entregado</c>. La placa sigue reservada
/// (NO liberar). El FUR/consolidado pierde la vigencia (<c>ConsolidadoMaestroVigente = false</c>).
/// </para>
///
/// <para>
/// <b>Aprobar un trámite <c>Asignado</c></b> → pasa a <c>Preasignacion</c> usando
/// <see cref="ITramiteLifecycleService"/> (libera la placa vía el mecanismo existente, Actor OT).
/// </para>
///
/// <para>
/// <b>Rechazar</b> → estado y placa iguales. La fila queda <c>rechazada</c>. No se puede crear
/// otra solicitud en ese trámite.
/// </para>
///
/// <para>
/// No usa «Cambiar estado administrativo» (<c>AdminCambiarEstadoHandler</c>) ni la revocatoria.
/// El mandatario no entra. No deja el trámite en <c>Revocado</c>.
/// </para>
/// </summary>
public sealed class DecideReturnRequestHandler(
    IProcedureInstanceRepository instanceRepo,
    IProcedureReturnRequestRepository returnRepo,
    ITramiteTransitionRecorder transitionRecorder,
    ITramiteLifecycleService lifecycleService)
{
    public const string ObservacionesRequeridas = "observaciones_decision_requeridas";
    public const string SolicitudNoEncontrada = "solicitud_devolucion_no_encontrada";
    public const string SolicitudNoEsPendiente = "solicitud_devolucion_no_pendiente";
    public const string DecisionInvalida = "decision_invalida";

    public const string EventoTipo_Aprobada = "solicitud_superadmin_aprobada";
    public const string EventoTipo_Rechazada = "solicitud_superadmin_rechazada";

    public async Task<(DecideReturnRequestResult? Result, string? Error, string? ErrorDetail)> HandleAsync(
        DecideReturnRequestCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        // AC4 — observaciones obligatorias al decidir (fail-fast, sin IO)
        if (string.IsNullOrWhiteSpace(command.DecisionObservations))
            return (null, ObservacionesRequeridas,
                "Las observaciones son obligatorias. Sin ellas no se registra la decisión.");

        var decisionNorm = command.Decision?.Trim().ToLowerInvariant() ?? string.Empty;
        if (decisionNorm is not ReturnRequestDecision.Aprobar and not ReturnRequestDecision.Rechazar)
            return (null, DecisionInvalida,
                $"La decisión debe ser '{ReturnRequestDecision.Aprobar}' o '{ReturnRequestDecision.Rechazar}'.");

        // Leer el trámite (mismo tenant-scoping que el resto de la API)
        var instance = await instanceRepo.GetByIdAsync(command.ProcedureInstanceId, command.TenantId, ct)
            .ConfigureAwait(false);
        if (instance is null)
            return (null, TramiteEstadoErrores.NoEncontrado, null);

        // Leer la solicitud de devolución
        var request = await returnRepo.FindByProcedureInstanceIdAsync(command.ProcedureInstanceId, ct)
            .ConfigureAwait(false);
        if (request is null)
            return (null, SolicitudNoEncontrada,
                "No existe una solicitud de devolución para este trámite.");
        if (!string.Equals(request.Status, ProcedureReturnRequestStatus.Pendiente, StringComparison.Ordinal))
            return (null, SolicitudNoEsPendiente,
                $"La solicitud de devolución ya fue decidida (estado: '{request.Status}').");

        var now = DateTimeOffset.UtcNow;
        var approving = string.Equals(decisionNorm, ReturnRequestDecision.Aprobar, StringComparison.Ordinal);

        string? newTramiteStatus = null;

        if (approving)
        {
            // AC1 — Aprobado → Entregado (bypass de la máquina de estados: la arista Aprobado→Entregado
            // no existe en TramiteStateMachine porque el flujo normal es Aprobado→Revocado; aquí es
            // una devolución administrativa que usa el recorder directamente, igual que AdminCambiarEstadoHandler
            // pero permitiendo 'aprobado' como origen).
            if (string.Equals(instance.Status, TramiteEstado.Aprobado, StringComparison.Ordinal))
            {
                var from = instance.Status;
                instance.Status = TramiteEstado.Entregado;
                instance.UpdatedAt = now;
                // FUR/consolidado deja de ser vigente (el PO lo pidió explícitamente)
                instance.ConsolidadoMaestroVigente = false;

                await transitionRecorder.RecordAsync(new TramiteTransitionRecord(
                    command.TenantId, instance.Id, from, TramiteEstado.Entregado,
                    FrasePaso(TramiteEstado.Entregado),
                    command.DecidedByUserId, now,
                    Metadata: JsonSerializer.Serialize(new { origin = "devolucion_superadmin" })), ct)
                    .ConfigureAwait(false);

                await instanceRepo.AddEventAsync(new ProcedureInstanceEvent
                {
                    Id = Guid.NewGuid(),
                    TenantId = command.TenantId,
                    ProcedureInstanceId = instance.Id,
                    Tipo = EventoTipo_Aprobada,
                    Payload = JsonSerializer.Serialize(new
                    {
                        return_request_id = request.Id,
                        origin_state = request.OriginState,
                        new_state = TramiteEstado.Entregado,
                        decided_by_name = command.DecidedByName,
                        observations = command.DecisionObservations?.Trim(),
                    }),
                    CreatedAt = now,
                    CreatedBy = command.DecidedByUserId,
                }, ct).ConfigureAwait(false);

                newTramiteStatus = TramiteEstado.Entregado;
            }
            // AC2 — Asignado → Preasignacion (libera la placa usando el mecanismo existente del lifecycle service)
            else if (string.Equals(instance.Status, TramiteEstado.Asignado, StringComparison.Ordinal))
            {
                var outcome = await lifecycleService.TransitionAsync(new TramiteTransitionCommand(
                    instance.Id,
                    command.TenantId,
                    TramiteEstado.Preasignacion,
                    FrasePaso(TramiteEstado.Preasignacion),
                    command.DecidedByUserId,
                    Actor: TramiteActor.Ot), ct).ConfigureAwait(false);

                if (!outcome.Success)
                    return (null, outcome.ErrorCode ?? "lifecycle_error",
                        outcome.ErrorDetail ?? "No se pudo realizar la transición de estado.");

                // La transición cambia el estado. La placa sigue en el trámite y en el inventario
                // hasta que se suelta aquí: vuelve a disponible y desaparece de la fila.
                var liberada = outcome.Instance ?? instance;
                liberada.Plate = null;
                liberada.PlateAssignedAt = null;
                await instanceRepo.ReleasePlateReservationAsync(instance.Id, now, ct).ConfigureAwait(false);

                await instanceRepo.AddEventAsync(new ProcedureInstanceEvent
                {
                    Id = Guid.NewGuid(),
                    TenantId = command.TenantId,
                    ProcedureInstanceId = instance.Id,
                    Tipo = EventoTipo_Aprobada,
                    Payload = JsonSerializer.Serialize(new
                    {
                        return_request_id = request.Id,
                        origin_state = request.OriginState,
                        new_state = TramiteEstado.Preasignacion,
                        decided_by_name = command.DecidedByName,
                        observations = command.DecisionObservations?.Trim(),
                    }),
                    CreatedAt = now,
                    CreatedBy = command.DecidedByUserId,
                }, ct).ConfigureAwait(false);

                newTramiteStatus = TramiteEstado.Preasignacion;
            }
            else
            {
                // El trámite cambió de estado desde que se creó la solicitud (raro, pero defensivo)
                return (null, "estado_tramite_incompatible",
                    $"El trámite ya no está en '{request.OriginState}'. El estado actual es '{instance.Status}'.");
            }
        }
        else
        {
            // AC3 — Rechazar: estado y placa iguales, solo se marca la fila
            await instanceRepo.AddEventAsync(new ProcedureInstanceEvent
            {
                Id = Guid.NewGuid(),
                TenantId = command.TenantId,
                ProcedureInstanceId = instance.Id,
                Tipo = EventoTipo_Rechazada,
                Payload = JsonSerializer.Serialize(new
                {
                    return_request_id = request.Id,
                    decided_by_name = command.DecidedByName,
                    observations = command.DecisionObservations?.Trim(),
                }),
                CreatedAt = now,
                CreatedBy = command.DecidedByUserId,
            }, ct).ConfigureAwait(false);
        }

        // Actualizar la solicitud
        request.Status = approving ? ProcedureReturnRequestStatus.Aprobada : ProcedureReturnRequestStatus.Rechazada;
        request.DecisionObservations = command.DecisionObservations?.Trim();
        request.DecidedByName = (command.DecidedByName ?? string.Empty).Trim();
        request.DecidedAt = now;
        returnRepo.Update(request);

        await returnRepo.SaveChangesAsync(ct).ConfigureAwait(false);

        return (new DecideReturnRequestResult(
            request.Id,
            request.Status,
            newTramiteStatus), null, null);
    }

    /// <summary>Frase del historial de estados, la misma de la demo: el resultado del paso, no las observaciones.</summary>
    private static string FrasePaso(string estado) => estado switch
    {
        TramiteEstado.Entregado => "Resultado: el trámite pasó a Entregado.",
        TramiteEstado.Preasignacion => "Resultado: el trámite pasó a Preasignación.",
        _ => $"Resultado: el trámite pasó a {estado}.",
    };
}
