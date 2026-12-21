using Flit.Tramites.Application.UseCases.ReturnRequests;
using Flit.Tramites.Application.UseCases.RuntConfirmation;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.RuntConfirmation;
using Microsoft.Extensions.Logging;

namespace Flit.Infrastructure.Runt;

/// <summary>
/// HU #15121 — comprueba, al enviar la solicitud de devolución, si el TRÁMITE ya está aprobado en el RUNT.
///
/// <para>
/// Que el RUNT devuelva el vehículo no dice nada: un VIN precargado existe sin ninguna aprobación, y en
/// traspaso u otros el vehículo existe siempre. «Aprobado» es lo mismo que en Confirmación RUNT: se usa su
/// plan de consulta (<see cref="RuntConfirmationRunner.QueryPlan"/>), su motor
/// (<see cref="RuntConfirmationEvaluator"/>, con fecha de corte = radicación) y su desempate por placa.
/// </para>
///
/// <list type="table">
/// <item><term>Confirmed</term><description><see cref="RuntCheckOutcome.AlreadyRegistered"/>: se bloquea.</description></item>
/// <item><term>Pending, Discrepancy (rechazado por el RUNT)</term><description><see cref="RuntCheckOutcome.NotRegistered"/>: no hay aprobación.</description></item>
/// <item><term>Unverifiable (historial oculto, tipo sin equivalente RUNT)</term><description><see cref="RuntCheckOutcome.NotRegistered"/>: no hay aprobación demostrable y la decide el super admin.</description></item>
/// <item><term>Error</term><description><see cref="RuntCheckOutcome.Error"/>: se puede reintentar.</description></item>
/// <item><term>Expediente sin los datos que exige el plan de consulta</term><description><see cref="RuntCheckOutcome.IncompleteData"/>.</description></item>
/// </list>
///
/// <para>No guarda intentos ni crudos ni toca las columnas <c>runt_*</c>: es una comprobación, no una corrida.</para>
/// </summary>
internal sealed class RuntReturnRequestChecker(
    IRuntVehicleRawClient client,
    IRuntConfirmationSettingsRepository settingsRepo,
    IRuntConfirmationStore confirmationStore,
    ILogger<RuntReturnRequestChecker> logger) : IRuntReturnRequestChecker
{
    public async Task<RuntCheckResult> CheckAsync(ProcedureInstance instance, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(instance);

        if (instance.RuntConfirmedAt is not null)
            return RuntCheckOutcome.AlreadyRegistered;

        var candidate = await confirmationStore.GetCandidateAsync(instance.Id, ct).ConfigureAwait(false);
        if (candidate?.RuntConfirmedAt is not null)
            return RuntCheckOutcome.AlreadyRegistered;

        // Validación local. Solo actúa si FLIT_RUNT_DEVOLUCION_SIMULAR nombra el radicado.
        // Formato: FT1-0000332:no,FT1-0002215:si
        // si = ya aprobado en el RUNT (no se puede pedir). no = sin aprobación (sí se puede pedir).
        // La simulación fuerza el resultado sin mirar el tipo de trámite ni las solicitudes del RUNT.
        var simulated = SimulatedOutcome(instance.ReferenceNumber);
        if (simulated is { } forced)
        {
            RuntReturnCheckerLog.Simulated(logger, instance.ReferenceNumber, forced.ToString());
            return forced;
        }

        if (candidate is null)
            return RuntCheckOutcome.Error;

        // Tipo sin trámite equivalente en el RUNT: el veredicto es No verificable diga lo que diga el
        // proveedor, así que no se paga la consulta.
        if (RuntProcedureEquivalence.Find(candidate.ProcedureTypeCode) is null)
            return Verdict(instance.Id, RuntConfirmationVerdict.Unverifiable);

        var plan = RuntConfirmationRunner.QueryPlan.For(candidate);
        if (plan.Unverifiable is not null)
        {
            if (string.IsNullOrWhiteSpace(candidate.Plate) && string.IsNullOrWhiteSpace(candidate.Vin))
                return RuntCheckOutcome.NotRegistered;

            RuntReturnCheckerLog.MissingIdentity(logger, instance.Id);
            return new RuntCheckResult(RuntCheckOutcome.IncompleteData, MissingData(candidate));
        }

        try
        {
            var settings = await settingsRepo.GetAsync(ct).ConfigureAwait(false);
            var verdict = await EvaluateAsync(
                candidate, plan, settings.ProviderKey ?? RuntConfirmationProviderKeys.Kyverum, ct).ConfigureAwait(false);
            return Verdict(instance.Id, verdict);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Solo el tipo de la excepción: el mensaje del proveedor puede traer documentos.
            RuntReturnCheckerLog.ConsultFailed(logger, instance.Id, ex.GetType().Name);
            return RuntCheckOutcome.Error;
        }
    }

    /// <summary>Nombra lo que <see cref="RuntConfirmationRunner.QueryPlan"/> exige y el expediente no tiene.</summary>
    private static string MissingData(RuntConfirmationCandidate candidate)
    {
        if (candidate.Family == ProcedureFamily.Matriculas)
            return "el VIN, o la placa con el documento del propietario";

        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(candidate.Plate))
            missing.Add("la placa");

        if (candidate.Family == ProcedureFamily.Traspaso)
        {
            if (candidate.Seller is null)
                missing.Add("el documento del vendedor");
            if (candidate.Buyer is null)
                missing.Add("el documento del comprador");
        }
        else if ((candidate.Owner ?? candidate.Buyer ?? candidate.Seller) is null)
        {
            missing.Add("el documento del propietario");
        }

        return string.Join(" y ", missing);
    }

    /// <summary>Mismas consultas, en el mismo orden, que <see cref="RuntConfirmationRunner"/> para un trámite.</summary>
    private async Task<RuntConfirmationVerdict> EvaluateAsync(
        RuntConfirmationCandidate candidate, RuntConfirmationRunner.QueryPlan plan, string providerKey, CancellationToken ct)
    {
        Task<RuntRawQueryResult> Consult(RuntRawQuery query)
        {
            RuntReturnCheckerLog.Consulting(logger, candidate.InstanceId, providerKey, query.Vin is not null ? "vin" : "placa");
            return client.ConsultAsync(providerKey, query with { TenantId = candidate.TenantId }, ct);
        }

        // Un «no encontrado» sin cuerpo es un dato para el motor, no una ausencia.
        string? Json(RuntRawQueryResult result) =>
            result.RawJson ?? (result.Outcome == RuntRawOutcome.NotFound
                ? RuntVehicleSnapshotParser.NotFoundPayload(providerKey, null, result.Message)
                : null);

        // Traspaso: en secuencia y vendedor primero (el proveedor colapsa consultas simultáneas de una placa).
        var seller = plan.Seller is null ? null : await Consult(plan.Seller).ConfigureAwait(false);
        var primary = await Consult(plan.Primary!).ConfigureAwait(false);

        if (primary.Outcome == RuntRawOutcome.Error || seller?.Outcome == RuntRawOutcome.Error
            || (seller is not null && RuntConfirmationRunner.ProviderCollapsed(plan, primary, seller)))
            return RuntConfirmationVerdict.Error;

        var baseline = await confirmationStore
            .GetBaselinePayloadJsonAsync(candidate.InstanceId, candidate.CutoffAt, ct).ConfigureAwait(false);
        var sellerJson = seller is null ? null : Json(seller);
        var decision = RuntConfirmationEvaluator.Evaluate(candidate, Json(primary), sellerJson, baseline);

        // Desempate de matrícula: el historial no sirvió pero el RUNT ya reporta placa.
        if (decision.TiebreakPlate is { } plate && (candidate.Buyer ?? candidate.Owner) is { } owner)
        {
            var tiebreak = await Consult(RuntRawQuery.ByPlate(plate, owner)).ConfigureAwait(false);
            if (tiebreak.Outcome == RuntRawOutcome.Error)
                return RuntConfirmationVerdict.Error;

            decision = RuntConfirmationEvaluator.Evaluate(candidate, Json(primary), sellerJson, baseline, Json(tiebreak));
        }

        return decision.Verdict;
    }

    private RuntCheckOutcome Verdict(Guid instanceId, RuntConfirmationVerdict verdict)
    {
        RuntReturnCheckerLog.Verdict(logger, instanceId, verdict);
        return verdict switch
        {
            RuntConfirmationVerdict.Confirmed => RuntCheckOutcome.AlreadyRegistered,
            RuntConfirmationVerdict.Pending
                or RuntConfirmationVerdict.Discrepancy
                or RuntConfirmationVerdict.Unverifiable => RuntCheckOutcome.NotRegistered,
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
}

internal static partial class RuntReturnCheckerLog
{
    [LoggerMessage(Level = LogLevel.Warning,
        Message = "RuntReturnRequestChecker: SIMULACIÓN local para {Reference}. Resultado {Outcome}. No se llamó al proveedor.")]
    public static partial void Simulated(ILogger logger, string reference, string outcome);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "RuntReturnRequestChecker: consultando RUNT para el trámite {InstanceId} con {Provider} por {Kind}.")]
    public static partial void Consulting(ILogger logger, Guid instanceId, string provider, string kind);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "RuntReturnRequestChecker: trámite {InstanceId}, veredicto {Verdict}.")]
    public static partial void Verdict(ILogger logger, Guid instanceId, RuntConfirmationVerdict verdict);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "RuntReturnRequestChecker: el trámite {InstanceId} tiene placa o VIN, pero no los documentos para consultar al RUNT.")]
    public static partial void MissingIdentity(ILogger logger, Guid instanceId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "RuntReturnRequestChecker: no se pudo comprobar el trámite {InstanceId} en el RUNT ({ExceptionType}).")]
    public static partial void ConsultFailed(ILogger logger, Guid instanceId, string exceptionType);
}
