using System.Text.Json;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.ReturnRequests;
using Flit.Tramites.Domain.Tramites.Estados;
using Microsoft.Extensions.Logging;

namespace Flit.Tramites.Application.UseCases.ReturnRequests;

/// <summary>Solicitud de devolución de estado — comando del organismo de tránsito (HU #15121).</summary>
public sealed record SubmitReturnRequestCommand(
    Guid ProcedureInstanceId,
    Guid TenantId,
    string? RequesterObservations,
    Guid? RequestedByUserId,
    string RequestedByName);

/// <summary>Resultado exitoso (HTTP 201 Created).</summary>
public sealed record SubmitReturnRequestResult(
    Guid Id,
    Guid ProcedureInstanceId,
    string Status,
    string OriginState,
    DateTimeOffset RequestedAt);

/// <summary>Resultado del chequeo RUNT al enviar (HU #15121 AC1–AC3).</summary>
public enum RuntCheckOutcome
{
    /// <summary>RUNT no tiene el trámite registrado. Se puede proceder.</summary>
    NotRegistered,
    /// <summary>RUNT ya tiene el trámite registrado. No se puede cambiar el estado.</summary>
    AlreadyRegistered,
    /// <summary>La consulta al RUNT falló (timeout / error de red). Se puede reintentar.</summary>
    Error,
    /// <summary>Al expediente le faltan datos para consultar al RUNT. Reintentar no sirve: hay que completarlos.</summary>
    IncompleteData,
}

/// <summary>Resultado del chequeo y, con <see cref="RuntCheckOutcome.IncompleteData"/>, qué dato falta.</summary>
public sealed record RuntCheckResult(RuntCheckOutcome Outcome, string? MissingData = null)
{
    public static implicit operator RuntCheckResult(RuntCheckOutcome outcome) => new(outcome);

    /// <summary>Mensaje para el usuario, igual al pedir y al aprobar.</summary>
    public string IncompleteDataDetail =>
        $"Para consultar el RUNT falta {MissingData ?? "información del trámite"}. "
        + "No se puede devolver el estado hasta que se complete.";
}

/// <summary>
/// Puerto de consulta sincrónica al RUNT en el momento de enviar la solicitud (HU #15121).
/// La implementación (en <c>Flit.Infrastructure</c>) usa <c>IRuntVehicleRawClient</c> y
/// <c>IRuntConfirmationSettingsRepository</c>; los tests usan un doble.
/// </summary>
public interface IRuntReturnRequestChecker
{
    Task<RuntCheckResult> CheckAsync(
        Flit.Tramites.Domain.Entities.ProcedureInstance instance,
        CancellationToken ct = default);
}

/// <summary>
/// Envuelve el trabajo de base de datos en el ámbito (transacción + RLS) del tenant dueño del trámite.
/// Puede ejecutar <paramref name="work"/> más de una vez (reintentos de la estrategia de ejecución).
/// </summary>
public delegate Task ReturnRequestDbScope(Func<Task> work, CancellationToken ct);

/// <summary>
/// «Pedir la devolución del estado» (HU #15121): el organismo de tránsito envía una solicitud
/// de devolución del estado de un trámite <c>Aprobado</c> o <c>Asignado</c>.
///
/// <para>Flujo:</para>
/// <list type="number">
/// <item>Validación estructural: observaciones no vacías (AC4).</item>
/// <item>Lectura del trámite — 404 si no existe.</item>
/// <item>Validación de estado: solo <c>aprobado</c> o <c>asignado</c> (regla de negocio cerrada).</item>
/// <item>Unicidad: una sola fila por trámite — 409 si ya existe.</item>
/// <item>Consulta RUNT síncrona (AC1–AC3): ya registrado → 409; fallo → 503; no existe → continuar.</item>
/// <item>Creación de la fila + evento de bitácora + SaveChanges.</item>
/// <item>Notificación best-effort (HU #15122).</item>
/// </list>
/// </summary>
public sealed class SubmitReturnRequestHandler(
    IProcedureInstanceRepository instanceRepo,
    IProcedureReturnRequestRepository returnRepo,
    IRuntReturnRequestChecker runtChecker,
    IReturnRequestNotifier notifier,
    ILogger<SubmitReturnRequestHandler> logger)
{
    // Códigos de error (HU #15121, reglas de negocio cerradas)
    public const string ObservacionesRequeridas = "observaciones_requeridas";
    public const string EstadoNoPermitido = "estado_no_permitido_devolucion";
    public const string SolicitudYaExiste = "solicitud_devolucion_existente";
    public const string RuntYaConfirmado = "runt_ya_confirmado_en_envio";
    public const string ConsultaRuntFallida = "consulta_runt_fallida_en_envio";
    /// <summary>Mismo código al pedir y al aprobar.</summary>
    public const string RuntDatosIncompletos = "runt_datos_incompletos";

    public const string EventoTipo = "solicitud_operaciones_creada";

    private const string SolicitudYaExisteDetalle =
        "Ya existe una solicitud de devolución para este trámite. No se puede crear otra.";

    private static readonly HashSet<string> EstadosPermitidos =
        new(StringComparer.Ordinal)
        {
            TramiteEstado.Aprobado,
            TramiteEstado.Asignado,
        };

    public Task<(SubmitReturnRequestResult? Result, string? Error, string? ErrorDetail)> HandleAsync(
        SubmitReturnRequestCommand command,
        CancellationToken ct = default) =>
        HandleAsync(command, static (work, _) => work(), ct);

    /// <summary>
    /// Variante con ámbito de base de datos: las lecturas y la escritura van dentro de
    /// <paramref name="dbScope"/>; la consulta al RUNT (externa y lenta) queda FUERA, para no sostener
    /// una transacción abierta ni repetirla en un reintento.
    /// </summary>
    public async Task<(SubmitReturnRequestResult? Result, string? Error, string? ErrorDetail)> HandleAsync(
        SubmitReturnRequestCommand command,
        ReturnRequestDbScope dbScope,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(dbScope);

        // AC4 — observaciones obligatorias (fail-fast, sin IO)
        if (string.IsNullOrWhiteSpace(command.RequesterObservations))
            return (null, ObservacionesRequeridas,
                "Las observaciones son obligatorias. Sin ellas no se envía la solicitud.");

        // Leer el trámite y la solicitud previa
        ProcedureInstance? instance = null;
        ProcedureReturnRequest? existing = null;
        await dbScope(async () =>
        {
            instance = await instanceRepo.GetByIdAsync(command.ProcedureInstanceId, command.TenantId, ct)
                .ConfigureAwait(false);
            existing = await returnRepo.FindByProcedureInstanceIdAsync(command.ProcedureInstanceId, ct)
                .ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
        if (instance is null)
            return (null, TramiteEstadoErrores.NoEncontrado, null);

        // Estado permitido
        if (!EstadosPermitidos.Contains(instance.Status))
            return (null, EstadoNoPermitido,
                $"El botón de devolución solo aplica a trámites en Aprobado o Asignado. El trámite está en '{instance.Status}'.");

        // Unicidad — una sola fila por trámite, para siempre (incluye rechazadas)
        if (existing is not null)
            return (null, SolicitudYaExiste, SolicitudYaExisteDetalle);

        // AC1–AC3 — consulta RUNT síncrona
        var runt = await runtChecker.CheckAsync(instance, ct).ConfigureAwait(false);
        switch (runt.Outcome)
        {
            case RuntCheckOutcome.AlreadyRegistered:
                return (null, RuntYaConfirmado,
                    "Este trámite ya está confirmado en el RUNT. El estado no se puede cambiar.");
            case RuntCheckOutcome.Error:
                return (null, ConsultaRuntFallida,
                    "No pudimos consultar el RUNT. Inténtalo de nuevo.");
            case RuntCheckOutcome.IncompleteData:
                return (null, RuntDatosIncompletos, runt.IncompleteDataDetail);
        }

        // AC1 — crear la solicitud pendiente (el estado del trámite NO cambia aquí)
        var now = DateTimeOffset.UtcNow;
        var request = new ProcedureReturnRequest
        {
            Id = Guid.CreateVersion7(),
            ProcedureInstanceId = instance.Id,
            TenantId = command.TenantId,
            OriginState = instance.Status,
            Status = ProcedureReturnRequestStatus.Pendiente,
            RequesterObservations = command.RequesterObservations.Trim(),
            RequestedByName = (command.RequestedByName ?? string.Empty).Trim(),
            RequestedAt = now,
        };
        returnRepo.Add(request);

        // Evento de bitácora — el nombre sale de ProcedureInstanceEvent.createdByName (via RequestedByName)
        await instanceRepo.AddEventAsync(new ProcedureInstanceEvent
        {
            Id = Guid.NewGuid(),
            TenantId = command.TenantId,
            ProcedureInstanceId = instance.Id,
            Tipo = EventoTipo,
            Payload = JsonSerializer.Serialize(new
            {
                return_request_id = request.Id,
                origin_state = request.OriginState,
                requested_by_name = request.RequestedByName,
                observaciones = request.RequesterObservations,
            }),
            CreatedAt = now,
            CreatedBy = command.RequestedByUserId,
        }, ct).ConfigureAwait(false);

        // HU #15122 — el aviso entra en la outbox ANTES del único SaveChanges, para que quede
        // en la misma confirmación que la solicitud. Un fallo al armarlo no revierte el pedido.
        try
        {
            await notifier.NotifyCreatedAsync(new ReturnRequestCreatedEvent(
                instance.Id,
                command.TenantId,
                request.Id,
                request.RequestedByName,
                instance.Plate ?? string.Empty,
                instance.ReferenceNumber,
                request.OriginState,
                request.RequesterObservations,
                instance.TransitOfficeId), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            SubmitReturnRequestLog.NotifyFailed(logger, request.Id, ex);
        }

        // Lo anterior solo registra cambios en memoria: un reintento repite el guardado, no las altas.
        try
        {
            await dbScope(() => returnRepo.SaveChangesAsync(ct), ct).ConfigureAwait(false);
        }
        catch (ReturnRequestAlreadyExistsException)
        {
            // Doble envío o dos usuarios a la vez: otro guardó primero entre la lectura y este guardado.
            return (null, SolicitudYaExiste, SolicitudYaExisteDetalle);
        }

        return (new SubmitReturnRequestResult(
            request.Id,
            instance.Id,
            request.Status,
            request.OriginState,
            now), null, null);
    }
}

internal static partial class SubmitReturnRequestLog
{
    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Solicitud de devolución {ReturnRequestId}: falló el encolado de la notificación (best-effort, no revierte la solicitud).")]
    public static partial void NotifyFailed(ILogger logger, Guid returnRequestId, Exception ex);
}
