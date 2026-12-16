using Flit.Tramites.Application.UseCases.ReturnRequests;
using Flit.Tramites.Application.UseCases.RuntConfirmation;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.RuntConfirmation;
using Microsoft.Extensions.Logging;

namespace Flit.Infrastructure.Runt;

/// <summary>
/// HU #15121 — comprueba si el trámite ya está registrado en el RUNT en el momento de enviar
/// la solicitud de devolución (consulta síncrona).
///
/// <para>
/// Estrategia:
/// <list type="number">
/// <item>Si <c>RuntConfirmedAt != null</c> → ya confirmado por la corrida de Confirmación RUNT
/// → <see cref="RuntCheckOutcome.AlreadyRegistered"/> sin llamar al proveedor.</item>
/// <item>Si no hay placa en el trámite → no se puede consultar → <see cref="RuntCheckOutcome.NotRegistered"/>
/// (permisivo: si no hay placa el RUNT tampoco puede haberlo registrado).</item>
/// <item>Consulta real al proveedor configurado en <c>RuntConfirmationSettings</c>:
/// <c>Found</c> → <see cref="RuntCheckOutcome.AlreadyRegistered"/>;
/// <c>NotFound</c> → <see cref="RuntCheckOutcome.NotRegistered"/>;
/// <c>Error</c> → <see cref="RuntCheckOutcome.Error"/>.</item>
/// </list>
/// </para>
/// </summary>
internal sealed class RuntReturnRequestChecker(
    IRuntVehicleRawClient client,
    IRuntConfirmationSettingsRepository settingsRepo,
    ILogger<RuntReturnRequestChecker> logger) : IRuntReturnRequestChecker
{
    public async Task<RuntCheckOutcome> CheckAsync(ProcedureInstance instance, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(instance);

        // Ruta rápida: la corrida de Confirmación RUNT ya lo marcó como confirmado
        if (instance.RuntConfirmedAt is not null)
            return RuntCheckOutcome.AlreadyRegistered;

        // Sin placa no hay consulta posible
        var plate = instance.Plate?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(plate))
            return RuntCheckOutcome.NotRegistered;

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

        var query = RuntRawQuery.ByPlate(plate, new RuntDocument("CC", "00000000"));
        RuntRawQueryResult result;
        try
        {
            result = await client.ConsultAsync(providerKey, query with { TenantId = instance.TenantId }, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            RuntReturnCheckerLog.ConsultFailed(logger, instance.Id, plate, ex);
            return RuntCheckOutcome.Error;
        }

        return result.Outcome switch
        {
            RuntRawOutcome.Found => RuntCheckOutcome.AlreadyRegistered,
            RuntRawOutcome.NotFound => RuntCheckOutcome.NotRegistered,
            _ => RuntCheckOutcome.Error,
        };
    }
}

internal static partial class RuntReturnCheckerLog
{
    [LoggerMessage(Level = LogLevel.Warning,
        Message = "RuntReturnRequestChecker: no se pudo leer la configuración RUNT para el trámite {InstanceId}. Se trata como error.")]
    public static partial void SettingsFailed(ILogger logger, Guid instanceId, Exception ex);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "RuntReturnRequestChecker: consulta RUNT fallida para trámite {InstanceId} / placa {Plate}.")]
    public static partial void ConsultFailed(ILogger logger, Guid instanceId, string plate, Exception ex);
}
