using System.Security.Claims;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Admin.Domain.PlatePreassign;
using Flit.Api.Authorization;
using Flit.Tramites.Application.Notifications;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Flit.Api.Endpoints;

/// <summary>
/// HU #12849 (Feature #12846, Épica #12751) — la consola OT de preasignación de placa (HU #10651,
/// Feature #10587) se retiró: listar/crear/editar rangos, listar placas, compañías elegibles y
/// bloquear/desbloquear/revocar placa de rango responden 410 Gone
/// (<see cref="DeprecatedAdminPlateRangesEndpoints"/>). Ningún rango configurado antes decide ya la
/// asignación de placa de un trámite: <see cref="AssignPlateToProcedureAsync"/> siempre reserva fuera
/// de rango. Se conservan sin cambios de contrato <c>assign-plate</c>, <c>release-plate</c>,
/// <c>revoke</c> (alias) y <c>update-plate</c> del trámite: pertenecen al ciclo de vida del trámite en
/// <c>preasignacion</c>, no a la consola retirada.
/// </summary>
public static class AdminPlateRangesEndpoints
{
    public static IEndpointRouteBuilder MapAdminPlateRangesEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app
            .MapGroup("/api/v1/admin/plate-ranges")
            .RequireAuthorization(AdminAuthorization.OtModulePolicy)
            // HU #14966 (A5): trámite de un cliente fuera del alcance del usuario OT -> 403 OT_PROCEDURE_OUT_OF_SCOPE.
            .AddEndpointFilter<OtProcedureOutOfScopeFilter>()
            .WithTags("Admin · Preasignación de placa");

        // HU #12849 — consola de rangos retirada: 410 Gone, nunca 200 ni 404.
        group.MapGet("/", DeprecatedAdminPlateRangesEndpoints.Gone)
            .WithName("AdminPlateListRanges")
            .WithSummary("Retirado (410) — la consola de Preasignación de rango se retiró, Épica #12751")
            .Produces(StatusCodes.Status410Gone);
        group.MapGet("/plates", DeprecatedAdminPlateRangesEndpoints.Gone)
            .WithName("AdminPlateListPlates")
            .WithSummary("Retirado (410) — la consola de Preasignación de rango se retiró, Épica #12751")
            .Produces(StatusCodes.Status410Gone);
        group.MapGet("/eligible-companies", DeprecatedAdminPlateRangesEndpoints.Gone)
            .WithName("AdminPlateEligibleCompanies")
            .WithSummary("Retirado (410) — la consola de Preasignación de rango se retiró, Épica #12751")
            .Produces(StatusCodes.Status410Gone);
        group.MapPost("/", DeprecatedAdminPlateRangesEndpoints.Gone)
            .WithName("AdminPlateAssignRange")
            .WithSummary("Retirado (410) — la consola de Preasignación de rango se retiró, Épica #12751")
            .Produces(StatusCodes.Status410Gone);
        group.MapPut("/{rangeId:guid}", DeprecatedAdminPlateRangesEndpoints.Gone)
            .WithName("AdminPlateEditRange")
            .WithSummary("Retirado (410) — la consola de Preasignación de rango se retiró, Épica #12751")
            .Produces(StatusCodes.Status410Gone);
        group.MapPost("/plates/{plateId:guid}/block", DeprecatedAdminPlateRangesEndpoints.Gone)
            .WithName("AdminPlateBlock")
            .WithSummary("Retirado (410) — la consola de Preasignación de rango se retiró, Épica #12751")
            .Produces(StatusCodes.Status410Gone);
        group.MapPost("/plates/{plateId:guid}/unblock", DeprecatedAdminPlateRangesEndpoints.Gone)
            .WithName("AdminPlateUnblock")
            .WithSummary("Retirado (410) — la consola de Preasignación de rango se retiró, Épica #12751")
            .Produces(StatusCodes.Status410Gone);
        group.MapPost("/plates/{plateId:guid}/revoke", DeprecatedAdminPlateRangesEndpoints.Gone)
            .WithName("AdminPlateRevoke")
            .WithSummary("Retirado (410) — la consola de Preasignación de rango se retiró, Épica #12751")
            .Produces(StatusCodes.Status410Gone);

        // HU #10654 / ADR-0059 — el OT asigna una placa a un trámite en preasignacion.
        group.MapPost("/procedures/{instanceId:guid}/assign-plate", AssignPlateToProcedureAsync)
            .WithName("AdminPlateAssignToProcedure");

        // ADR-0059 (HU #12598) — «Liberar placa»: asignado → preasignacion. La ruta anterior (/revoke,
        // «Revocar placa») se conserva como alias hasta que el frontend migre (HU #12602).
        group.MapPost("/procedures/{instanceId:guid}/release-plate", ReleaseProcedurePlateAsync)
            .WithName("AdminPlateReleaseProcedure");
        group.MapPost("/procedures/{instanceId:guid}/revoke", ReleaseProcedurePlateAsync)
            .WithName("AdminPlateRevokeProcedure");

        // HU #12167 (Feature #12156) — el OT corrige la placa dentro de la ventana de 1 hora.
        group.MapPost("/procedures/{instanceId:guid}/update-plate", UpdateProcedurePlateAsync)
            .WithName("AdminPlateUpdateProcedure");

        return app;
    }

    private static async Task<IResult> ReleaseProcedurePlateAsync(
        Guid instanceId, RevokePlateRequest request, HttpContext http,
        IOtClientProcedureRepository otRepo, CancellationToken ct)
    {
        if (!RequestTenantResolver.TryResolveTenantId(http.User, out var otTenantId))
        {
            return Results.Problem(statusCode: 401, title: "Unauthorized", detail: "No se pudo resolver el OT.");
        }

        var result = await otRepo.ReleasePlateAsync(
            otTenantId, instanceId, request.Reason, ResolveUserId(http.User), "ot_console", ct)
            .ConfigureAwait(false);

        return result is null
            ? Results.Problem(statusCode: 422, title: "Unprocessable",
                detail: "No se pudo liberar la placa: el trámite no es accesible o no está en estado Asignado.")
            : Results.Ok(result);
    }

    private static async Task<IResult> AssignPlateToProcedureAsync(
        Guid instanceId, AssignPlateToProcedureRequest request, HttpContext http,
        IOtClientProcedureRepository otRepo, RegenerarDocumentosTrazadoHandler regeneracionTrazada,
        IPlateAssignmentEmailEnqueuer plateAssignmentEmailEnqueuer,
        FirmarImprontaManualSiListaHandler firmaImpronta,
        IConsolidadoRegeneracionQueue regeneracionQueue,
        BitacoraPlacaOtHandler bitacoraHandler,
        ILoggerFactory loggerFactory, CancellationToken ct)
    {
        if (!RequestTenantResolver.TryResolveTenantId(http.User, out var otTenantId))
        {
            return Results.Problem(statusCode: 401, title: "Unauthorized", detail: "No se pudo resolver el OT.");
        }

        if (string.IsNullOrWhiteSpace(request.Plate))
        {
            return Results.Problem(statusCode: 422, title: "Unprocessable", detail: "La placa es obligatoria.");
        }

        // HU #10800 / HU #12849 — la asignación siempre reserva fuera de rango: el formato se valida
        // sin condicionarlo a request.OutOfRange, que el backend ya ignora (AC1 HU #12849).
        if (!PlateRangeRules.IsValidPlate(request.Plate.Trim().ToUpperInvariant()))
        {
            return Results.Problem(statusCode: 422, title: "Unprocessable",
                detail: PlateRangeRules.InvalidPlateFormatMessage);
        }

        PlateAssignmentOutcome outcome;
        try
        {
            // HU #12849 (AC1) — el flag OutOfRange recibido se ignora a propósito: la consola de rangos
            // se retiró y toda asignación reserva fuera de rango. Se sigue enviando por compatibilidad
            // de firma con AssignPlateAsync, que ya no lo usa.
            outcome = await otRepo.AssignPlateAsync(
                otTenantId, instanceId, request.Plate, ResolveUserId(http.User), "ot_console", request.OutOfRange, ct)
                .ConfigureAwait(false);
        }
        catch (DbUpdateException ex)
        {
            // Índices únicos y row_version del inventario: el operador del OT necesita saber que debe
            // reintentar o elegir otra placa, no una traza de EF con un 500.
            AdminPlateRegenLog.AsignacionPlacaConflicto(
                loggerFactory.CreateLogger("AdminPlate.AssignPlate"), ex, instanceId);
            return Results.Problem(
                statusCode: 409,
                title: "Conflict",
                detail: $"No se pudo asignar la placa {request.Plate.Trim().ToUpperInvariant()}: el trámite o la placa cambiaron durante la operación. Verifique el estado del trámite e intente de nuevo.");
        }

        if (!outcome.Succeeded)
        {
            // Cada causa con su mensaje: el operador tiene que saber si debe elegir otra placa,
            // registrarla fuera de rango o revisar el estado del trámite. Si el repo aportó un
            // Detail concreto (p.ej. fuera de rango ya registrada), se prioriza sobre el genérico.
            var plate = request.Plate.Trim().ToUpperInvariant();
            var detail = outcome.Detail ?? outcome.Failure switch
            {
                PlateAssignmentFailure.PlateAlreadyAssigned =>
                    $"La placa {plate} ya está asignada a otro trámite de este organismo de tránsito. Elija una placa diferente.",
                PlateAssignmentFailure.PlateInUseByAnotherProcedure =>
                    $"La placa {plate} ya está registrada en otro trámite abierto. Elija una placa diferente.",
                PlateAssignmentFailure.PlateNotAvailable =>
                    $"La placa {plate} no está disponible en los rangos del organismo de tránsito. Elija una del rango o regístrela como fuera de rango.",
                PlateAssignmentFailure.NotPreassigned =>
                    "El trámite no está en Preasignación: no admite asignación de placa en su estado actual.",
                PlateAssignmentFailure.ProcedureNotAccessible =>
                    "El trámite no existe o el organismo de tránsito no tiene acceso vigente a él.",
                // Caso C 2026-11-09 + HU8 — el repo trae el literal del grupo (carro / moto / remolque /
                // maquinaria) en Detail; sin Detail no se sabe el grupo: unión de formatos, nunca «obligatoria».
                PlateAssignmentFailure.InvalidPlateFormatForClass => PlateRangeRules.InvalidPlateFormatMessage,
                _ => "La placa es obligatoria.",
            };

            var statusCode = outcome.Failure switch
            {
                PlateAssignmentFailure.PlateAlreadyAssigned => 409,
                PlateAssignmentFailure.PlateNotAvailable => 409,
                PlateAssignmentFailure.PlateInUseByAnotherProcedure => 409,
                PlateAssignmentFailure.ProcedureNotAccessible => 404,
                PlateAssignmentFailure.InvalidPlateFormatForClass => 422,
                _ => 422,
            };
            var title = statusCode switch
            {
                409 => "Conflict",
                404 => "Not Found",
                _ => "Unprocessable",
            };
            return Results.Problem(statusCode: statusCode, title: title, detail: detail);
        }

        var result = outcome.Procedure!;

        // HU #14177 — normalizar la placa igual que AssignPlateAsync para el evento de bitácora.
        var normalizedPlate = request.Plate.Trim().ToUpperInvariant();

        // HU #10995 — al asignar la placa (Flujo B), regenerar el FUR y los demás documentos en caliente
        // para que reflejen la placa recién escrita en field_values; la regeneración del FUR además invalida
        // los consolidados (se regeneran en la próxima consulta). Best-effort en el scope RLS del cliente:
        // un fallo aquí NO revierte la asignación de placa ya persistida.
        var procedure = await otRepo.GetByIdAsync(otTenantId, instanceId, ct).ConfigureAwait(false);
        if (procedure is not null)
        {
            // Bug #11613 — el generador señala los errores de negocio POR RETORNO (tupla), no por
            // excepción: descartarlo dejaba la placa asignada y los documentos sin regenerar, en
            // silencio y con 200 OK. El handler trazado inspecciona el retorno, loguea a Error y deja
            // un evento consultable. Best-effort intacto: la asignación de placa NO se revierte.
            try
            {
                // El retorno NO se descarta (era justo la forma del defecto que originó este bug): si la
                // regeneración falló y tampoco se pudo dejar la traza en la instancia, este log es el
                // único rastro que queda del fallo.
                var regeneracion = await otRepo
                    .ExecuteInClientTenantScopeAsync(
                        procedure.ClientTenantId,
                        () => regeneracionTrazada.HandleAsync(
                            instanceId,
                            procedure.ClientTenantId,
                            RegeneracionDocumentalOrigen.AsignacionPlaca,
                            ct),
                        ct)
                    .ConfigureAwait(false);

                if (!regeneracion.Ok && !regeneracion.TrazaPersistida)
                {
                    AdminPlateRegenLog.RegeneracionSinTraza(
                        loggerFactory.CreateLogger("AdminPlate.AssignPlateRegen"), instanceId, regeneracion.Error ?? "desconocido");
                }
            }
            catch (Exception ex)
            {
                // Red de seguridad: solo los fallos del scope RLS / conexión llegan hasta aquí.
                AdminPlateRegenLog.RegeneracionPlacaOmitida(
                    loggerFactory.CreateLogger("AdminPlate.AssignPlateRegen"), ex, instanceId);
            }

            // HU #12116 — con la placa ya reflejada en el FUR regenerado arriba, intenta firmar la
            // impronta manual si ya cumple los gates. Best-effort: no revierte la asignación.
            var firmaImprontaLogger = loggerFactory.CreateLogger("AdminPlate.AssignPlateFirmaImpronta");
            try
            {
                var firma = await otRepo
                    .ExecuteInClientTenantScopeAsync(
                        procedure.ClientTenantId,
                        () => firmaImpronta.HandleAsync(
                            instanceId, procedure.ClientTenantId, FirmaImprontaAutomaticaOrigen.AsignacionPlaca, ct),
                        ct)
                    .ConfigureAwait(false);
                AdminPlateRegenLog.FirmaImprontaResultado(
                    firmaImprontaLogger, instanceId, procedure.ClientTenantId, firma.Estado);
            }
            catch (Exception ex)
            {
                AdminPlateRegenLog.FirmaImprontaOmitida(firmaImprontaLogger, ex, instanceId);
            }

            // HU #12796 (AC3) / Bug #13055 — con el FUR ya regenerado (o fallido, en cuyo caso los
            // consolidados lo reintentan por FurVigenciaExpediente), se anticipan los dos consolidados.
            EncolarConsolidados(regeneracionQueue, procedure.ClientTenantId, instanceId);

            // HU #11485 (Feature #11482, ADR-0046) — aviso de correo al comprador tras asignar placa
            // (Flujo B). Best-effort en el scope RLS del cliente: un fallo NO revierte la asignación.
            try
            {
                var plate = request.Plate.Trim().ToUpperInvariant();
                await otRepo
                    .ExecuteInClientTenantScopeAsync(
                        procedure.ClientTenantId,
                        async () =>
                        {
                            await plateAssignmentEmailEnqueuer
                                .EnqueueAsync(procedure.ClientTenantId, instanceId, plate, ct)
                                .ConfigureAwait(false);
                            return 0;
                        },
                        ct)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                AdminPlateRegenLog.CorreoAsignacionPlacaOmitido(
                    loggerFactory.CreateLogger("AdminPlate.AssignPlateEmail"), ex, instanceId);
            }

            // HU #14177 — bitácora de placa asignada por el OT: anterior vacío (primera asignación),
            // nuevo la placa. Best-effort: la asignación ya está persistida aunque el evento falle.
            try
            {
                await otRepo.ExecuteInClientTenantScopeAsync(
                    procedure.ClientTenantId,
                    async () =>
                    {
                        await bitacoraHandler.HandleAsync(
                            procedure.ClientTenantId,
                            instanceId,
                            previousPlate: null, // Primera asignación desde preasignacion: sin placa previa.
                            newPlate: normalizedPlate,
                            changedBy: ResolveUserId(http.User),
                            ct);
                        return 0;
                    },
                    ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                AdminPlateRegenLog.BitacoraPlacaOmitida(
                    loggerFactory.CreateLogger("AdminPlate.AssignPlateBitacora"), ex, instanceId);
            }
        }

        return Results.Ok(result);
    }

    // HU #12167 (Feature #12156) — corrección de placa dentro de la ventana de 1 hora. Sin
    // regeneración de documentos ni correo de aviso: a diferencia de la asignación inicial (Flujo B),
    // esto es una corrección de digitación sobre un trámite que ya pudo haber avanzado; regenerar
    // documentos/avisar al comprador en cada corrección no está pedido por ningún AC de la HU y
    // duplicaría el aviso que ya salió con la asignación original.
    //
    // Bug #13055 — sí se anticipan los consolidados: el FUR persistido quedó con la placa anterior y
    // FurVigenciaExpediente hace que ambos lo regeneren antes de fusionar. No se re-envía el correo.
    private static async Task<IResult> UpdateProcedurePlateAsync(
        Guid instanceId, UpdatePlateRequest request, HttpContext http,
        IOtClientProcedureRepository otRepo, IConsolidadoRegeneracionQueue regeneracionQueue,
        BitacoraPlacaOtHandler bitacoraHandler,
        ILoggerFactory loggerFactory, CancellationToken ct)
    {
        if (!RequestTenantResolver.TryResolveTenantId(http.User, out var otTenantId))
        {
            return Results.Problem(statusCode: 401, title: "Unauthorized", detail: "No se pudo resolver el OT.");
        }

        if (string.IsNullOrWhiteSpace(request.Plate))
        {
            return Results.Problem(statusCode: 422, title: "Unprocessable", detail: "La placa es obligatoria.");
        }

        if (!PlateRangeRules.IsValidPlate(request.Plate.Trim().ToUpperInvariant()))
        {
            return Results.Problem(statusCode: 422, title: "Unprocessable",
                detail: PlateRangeRules.InvalidPlateFormatMessage);
        }

        // HU #14177 — capturar la placa anterior ANTES de la corrección para el evento de bitácora.
        var procedureBeforeUpdate = await otRepo.GetByIdAsync(otTenantId, instanceId, ct).ConfigureAwait(false);
        var previousPlate = procedureBeforeUpdate?.Placa ?? string.Empty;

        PlateAssignmentOutcome outcome;
        try
        {
            outcome = await otRepo.UpdatePlateAsync(
                otTenantId, instanceId, request.Plate, ResolveUserId(http.User), "ot_console", ct)
                .ConfigureAwait(false);
        }
        catch (DbUpdateException ex)
        {
            AdminPlateRegenLog.AsignacionPlacaConflicto(
                loggerFactory.CreateLogger("AdminPlate.UpdatePlate"), ex, instanceId);
            return Results.Problem(
                statusCode: 409,
                title: "Conflict",
                detail: $"No se pudo corregir la placa {request.Plate.Trim().ToUpperInvariant()}: el trámite o la placa cambiaron durante la operación. Verifique el estado del trámite e intente de nuevo.");
        }

        if (!outcome.Succeeded)
        {
            var plate = request.Plate.Trim().ToUpperInvariant();
            var detail = outcome.Detail ?? outcome.Failure switch
            {
                PlateAssignmentFailure.PlateInUseByAnotherProcedure =>
                    $"La placa {plate} ya está registrada en otro trámite abierto. Elija una placa diferente.",
                PlateAssignmentFailure.ProcedureNotAccessible =>
                    "El trámite no existe o el organismo de tránsito no tiene acceso vigente a él.",
                PlateAssignmentFailure.PlateUpdateWindowExpired =>
                    "Pasó más de 1 hora desde la asignación de la placa: ya no se puede corregir por este medio.",
                PlateAssignmentFailure.PlateUpdateAlreadyUsed =>
                    "Este trámite ya usó su única oportunidad de corregir la placa.",
                // Caso C 2026-11-09 (tanda 2) + HU8 — mismo criterio que la asignación (Detail del repo o unión).
                PlateAssignmentFailure.InvalidPlateFormatForClass => PlateRangeRules.InvalidPlateFormatMessage,
                // Bug #14904 — la corrección solo aplica en Asignado.
                PlateAssignmentFailure.NotAssigned =>
                    "Solo se puede corregir la placa de un trámite en estado Asignado.",
                PlateAssignmentFailure.PlateAlreadyAssigned =>
                    $"La placa {plate} ya está asignada a otro trámite de este organismo de tránsito. Elija una placa diferente.",
                _ => "La placa es obligatoria.",
            };

            var statusCode = outcome.Failure switch
            {
                PlateAssignmentFailure.PlateInUseByAnotherProcedure => 409,
                PlateAssignmentFailure.PlateAlreadyAssigned => 409,
                PlateAssignmentFailure.NotAssigned => 409,
                PlateAssignmentFailure.ProcedureNotAccessible => 404,
                PlateAssignmentFailure.PlateUpdateWindowExpired => 409,
                PlateAssignmentFailure.PlateUpdateAlreadyUsed => 409,
                PlateAssignmentFailure.InvalidPlateFormatForClass => 422,
                _ => 422,
            };
            var title = statusCode switch
            {
                409 => "Conflict",
                404 => "Not Found",
                _ => "Unprocessable",
            };
            return Results.Problem(statusCode: statusCode, title: title, detail: detail);
        }

        EncolarConsolidados(regeneracionQueue, outcome.Procedure!.ClientTenantId, instanceId);

        // HU #14177 — bitácora de placa corregida por el OT.
        var correctedPlate = request.Plate.Trim().ToUpperInvariant();
        try
        {
            await otRepo.ExecuteInClientTenantScopeAsync(
                outcome.Procedure.ClientTenantId,
                async () =>
                {
                    await bitacoraHandler.HandleAsync(
                        outcome.Procedure.ClientTenantId,
                        instanceId,
                        previousPlate,
                        correctedPlate,
                        changedBy: ResolveUserId(http.User),
                        ct);
                    return 0;
                },
                ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            AdminPlateRegenLog.BitacoraPlacaOmitida(
                loggerFactory.CreateLogger("AdminPlate.UpdatePlateBitacora"), ex, instanceId);
        }

        return Results.Ok(outcome.Procedure);
    }

    /// <summary>
    /// Anticipa los dos consolidados con el tenant CLIENTE dueño del trámite. Best-effort: un descarte
    /// de la cola no es un error del hito (el camino perezoso los reconstruye en la próxima vista).
    /// </summary>
    private static void EncolarConsolidados(IConsolidadoRegeneracionQueue queue, Guid clientTenantId, Guid instanceId)
    {
        queue.Encolar(clientTenantId, instanceId, TipoConsolidado.Wizard);
        queue.Encolar(clientTenantId, instanceId, TipoConsolidado.Maestro);
    }

    private static Guid? ResolveUserId(ClaimsPrincipal user)
    {
        var sub = user.FindFirstValue("sub");
        return Guid.TryParse(sub, out var id) ? id : null;
    }
}

/// <summary>Payload para asignar una placa a un trámite en preasignado (Flujo B). <c>OutOfRange</c> (HU #10800)
/// se conserva en el contrato mientras existan clientes que aún lo envíen, pero el backend lo IGNORA
/// desde HU #12849 (Feature #12846, Épica #12751): la asignación siempre reserva fuera de rango.</summary>
public sealed record AssignPlateToProcedureRequest(string Plate, bool OutOfRange = false);

/// <summary>Payload para revocar la preasignación de un trámite.</summary>
public sealed record RevokePlateRequest(string Reason);

/// <summary>HU #12167 (Feature #12156) — payload para corregir la placa dentro de la ventana de 1 hora.</summary>
public sealed record UpdatePlateRequest(string Plate);

/// <summary>Logging source-generated (CA1848) de la regeneración documental tras asignar placa. Sin PII.</summary>
internal static partial class AdminPlateRegenLog
{
    [LoggerMessage(Level = LogLevel.Warning,
        Message = "No se pudieron regenerar los documentos tras asignar la placa al trámite {InstanceId}; se conservan los previos.")]
    public static partial void RegeneracionPlacaOmitida(ILogger logger, Exception ex, Guid instanceId);

    [LoggerMessage(Level = LogLevel.Error,
        Message = "La regeneración documental tras asignar la placa al trámite {InstanceId} falló con {CodigoError} y la traza NO quedó persistida; el diagnóstico solo existe en estos logs.")]
    public static partial void RegeneracionSinTraza(ILogger logger, Guid instanceId, string codigoError);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Conflicto de persistencia al asignar la placa al trámite {InstanceId}; se responde 409 al OT.")]
    public static partial void AsignacionPlacaConflicto(ILogger logger, Exception ex, Guid instanceId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "No se pudo encolar el aviso de correo tras asignar la placa al trámite {InstanceId}; la asignación se conserva.")]
    public static partial void CorreoAsignacionPlacaOmitido(ILogger logger, Exception ex, Guid instanceId);

    // HU #14177 — el evento de bitácora de placa es best-effort: la placa ya está asignada/corregida.
    [LoggerMessage(Level = LogLevel.Warning,
        Message = "No se pudo registrar el evento de bitácora de placa para el trámite {InstanceId}; la asignación/corrección se conserva.")]
    public static partial void BitacoraPlacaOmitida(ILogger logger, Exception ex, Guid instanceId);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Firma automática de impronta tras asignar placa al trámite {InstanceId} (tenant {TenantId}): {Resultado}.")]
    public static partial void FirmaImprontaResultado(
        ILogger logger, Guid instanceId, Guid tenantId, FirmaImprontaAutomaticaEstado resultado);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "No se pudo evaluar la firma automática de impronta tras asignar la placa al trámite {InstanceId}; la asignación se conserva.")]
    public static partial void FirmaImprontaOmitida(ILogger logger, Exception ex, Guid instanceId);
}
