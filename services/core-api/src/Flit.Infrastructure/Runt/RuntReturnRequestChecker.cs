using Flit.Tramites.Application.UseCases.ReturnRequests;
using Flit.Tramites.Application.UseCases.RuntConfirmation;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.RuntConfirmation;
using Microsoft.Extensions.Logging;

namespace Flit.Infrastructure.Runt;

/// <summary>
/// HU #15121 — comprueba si el trámite ya está registrado en el RUNT en el momento de enviar
/// la solicitud de devolución (consulta síncrona al proveedor real).
///
/// <para>
/// La consulta es la misma que usa Confirmación RUNT (<see cref="RuntConfirmationRunner.QueryPlan"/>):
/// matrícula por VIN; si no hay VIN, placa con el documento real del propietario o del comprador.
/// No se inventa un documento.
/// </para>
///
/// <para>
/// Estrategia:
/// <list type="number">
/// <item>Si <c>RuntConfirmedAt != null</c> → ya confirmado por la corrida
/// → <see cref="RuntCheckOutcome.AlreadyRegistered"/> sin llamar al proveedor.</item>
/// <item>Sin VIN y sin placa → <see cref="RuntCheckOutcome.NotRegistered"/>.</item>
/// <item>Consulta real al proveedor de <c>RuntConfirmationSettings</c>:
/// <c>Found</c> → <see cref="RuntCheckOutcome.AlreadyRegistered"/>;
/// <c>NotFound</c> → <see cref="RuntCheckOutcome.NotRegistered"/>;
/// <c>Error</c> → <see cref="RuntCheckOutcome.Error"/>.</item>
/// </list>
/// </para>
/// </summary>
internal sealed class RuntReturnRequestChecker(
    IRuntVehicleRawClient client,
    IRuntConfirmationSettingsRepository settingsRepo,
    IRuntConfirmationStore confirmationStore,
    ILogger<RuntReturnRequestChecker> logger) : IRuntReturnRequestChecker
{
    public async Task<RuntCheckOutcome> CheckAsync(ProcedureInstance instance, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(instance);

        if (instance.RuntConfirmedAt is not null)
            return RuntCheckOutcome.AlreadyRegistered;

        var candidate = await confirmationStore.GetCandidateAsync(instance.Id, ct).ConfigureAwait(false);
        if (candidate?.RuntConfirmedAt is not null)
            return RuntCheckOutcome.AlreadyRegistered;

        // Validación local. Solo actúa si FLIT_RUNT_DEVOLUCION_SIMULAR nombra el radicado.
        // Formato: FT1-0000332:no,FT1-0002215:si
        // si = el proveedor devolvió el vehículo (no se puede pedir). no = no está (sí se puede pedir).
        // El tipo de trámite no cambia el veredicto: matrícula, traspaso u otros usan el mismo Found/NotFound.
        var simulated = SimulatedOutcome(instance.ReferenceNumber);
        if (simulated is { } forced)
        {
            RuntReturnCheckerLog.Simulated(logger, instance.ReferenceNumber, forced.ToString());
            return forced;
        }

        var query = BuildRealQuery(candidate, instance);
        if (query is null)
        {
            var plate = (candidate?.Plate ?? instance.Plate)?.Trim();
            var vin = (candidate?.Vin ?? instance.Vin)?.Trim();
            if (string.IsNullOrEmpty(plate) && string.IsNullOrEmpty(vin))
                return RuntCheckOutcome.NotRegistered;

            RuntReturnCheckerLog.MissingIdentity(logger, instance.Id);
            return RuntCheckOutcome.Error;
        }

        string providerKey;
        try
        {
            var settings = await settingsRepo.GetAsync(ct).ConfigureAwait(false);
            providerKey = settings.ProviderKey ?? RuntConfirmationProviderKeys.Kyverum;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            RuntReturnCheckerLog.SettingsFailed(logger, instance.Id, ex);
            return RuntCheckOutcome.Error;
        }

        RuntReturnCheckerLog.Consulting(logger, instance.Id, providerKey, query.SubjectKey, query.Vin is not null ? "vin" : "placa");

        RuntRawQueryResult result;
        try
        {
            result = await client.ConsultAsync(providerKey, query with { TenantId = instance.TenantId }, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            RuntReturnCheckerLog.ConsultFailed(logger, instance.Id, query.SubjectKey, ex);
            return RuntCheckOutcome.Error;
        }

        if (result.Outcome is not RuntRawOutcome.Found and not RuntRawOutcome.NotFound)
            RuntReturnCheckerLog.ProviderError(logger, instance.Id, query.SubjectKey, result.Message);

        return result.Outcome switch
        {
            RuntRawOutcome.Found => RuntCheckOutcome.AlreadyRegistered,
            RuntRawOutcome.NotFound => RuntCheckOutcome.NotRegistered,
            _ => RuntCheckOutcome.Error,
        };
    }

    /// <summary>
    /// <c>si</c>/<c>registrado</c> imita <see cref="RuntRawOutcome.Found"/>.
    /// <c>no</c>/<c>libre</c> imita <see cref="RuntRawOutcome.NotFound"/>.
    /// Sin variable, o sin el radicado, la consulta sigue siendo la real.
    /// </summary>
    private static RuntCheckOutcome? SimulatedOutcome(string? reference)
    {
        var raw = Environment.GetEnvironmentVariable("FLIT_RUNT_DEVOLUCION_SIMULAR");
        if (string.IsNullOrWhiteSpace(raw) || string.IsNullOrWhiteSpace(reference))
            return null;

        foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var bits = part.Split(':', 2, StringSplitOptions.TrimEntries);
            if (bits.Length != 2 || !bits[0].Equals(reference, StringComparison.OrdinalIgnoreCase))
                continue;

            return bits[1].ToLowerInvariant() switch
            {
                "si" or "registrado" or "encontrado" => RuntCheckOutcome.AlreadyRegistered,
                "no" or "libre" or "no-registrado" => RuntCheckOutcome.NotRegistered,
                _ => null,
            };
        }

        return null;
    }

    /// <summary>
    /// Misma prioridad que <c>RuntConfirmationRunner.QueryPlan.For</c>: el VIN de la matrícula,
    /// y si no la placa con el documento real del expediente.
    /// </summary>
    private static RuntRawQuery? BuildRealQuery(RuntConfirmationCandidate? candidate, ProcedureInstance instance)
    {
        var vin = (candidate?.Vin ?? instance.Vin)?.Trim().ToUpperInvariant();
        var plate = (candidate?.Plate ?? instance.Plate)?.Trim().ToUpperInvariant();
        var family = candidate?.Family ?? ProcedureFamily.Otros;

        if (family == ProcedureFamily.Matriculas)
        {
            if (!string.IsNullOrEmpty(vin))
                return RuntRawQuery.ByVin(vin);
            if (!string.IsNullOrEmpty(plate) && (candidate?.Buyer ?? candidate?.Owner) is { } matriculaDoc)
                return RuntRawQuery.ByPlate(plate, matriculaDoc);
            return null;
        }

        if (family == ProcedureFamily.Traspaso)
        {
            if (!string.IsNullOrEmpty(plate) && (candidate?.Buyer ?? candidate?.Seller) is { } traspasoDoc)
                return RuntRawQuery.ByPlate(plate, traspasoDoc);
            if (!string.IsNullOrEmpty(vin))
                return RuntRawQuery.ByVin(vin);
            return null;
        }

        if (!string.IsNullOrEmpty(plate) && (candidate?.Owner ?? candidate?.Buyer ?? candidate?.Seller) is { } owner)
            return RuntRawQuery.ByPlate(plate, owner);
        if (!string.IsNullOrEmpty(vin))
            return RuntRawQuery.ByVin(vin);
        return null;
    }
}

internal static partial class RuntReturnCheckerLog
{
    [LoggerMessage(Level = LogLevel.Warning,
        Message = "RuntReturnRequestChecker: SIMULACIÓN local para {Reference}. Resultado {Outcome}. No se llamó al proveedor.")]
    public static partial void Simulated(ILogger logger, string reference, string outcome);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "RuntReturnRequestChecker: consultando RUNT real para el trámite {InstanceId} con {Provider} por {Kind} {Subject}.")]
    public static partial void Consulting(ILogger logger, Guid instanceId, string provider, string subject, string kind);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "RuntReturnRequestChecker: el trámite {InstanceId} tiene placa o VIN, pero no el documento real para consultar al RUNT.")]
    public static partial void MissingIdentity(ILogger logger, Guid instanceId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "RuntReturnRequestChecker: no se pudo leer la configuración RUNT para el trámite {InstanceId}. Se trata como error.")]
    public static partial void SettingsFailed(ILogger logger, Guid instanceId, Exception ex);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "RuntReturnRequestChecker: consulta RUNT fallida para trámite {InstanceId} / {Subject}.")]
    public static partial void ConsultFailed(ILogger logger, Guid instanceId, string subject, Exception ex);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "RuntReturnRequestChecker: el proveedor respondió error para el trámite {InstanceId} / {Subject}. {Detail}")]
    public static partial void ProviderError(ILogger logger, Guid instanceId, string subject, string? detail);
}
