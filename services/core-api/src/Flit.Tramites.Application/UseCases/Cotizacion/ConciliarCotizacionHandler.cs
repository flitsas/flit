using System.Text.Json;
using Flit.Tramites.Domain.Repositories;
using Microsoft.Extensions.Logging;

namespace Flit.Tramites.Application.UseCases.Cotizacion;

/// <summary>
/// HU #15312 — registra la factura del organismo y la compara con el rubro cotizado. La nueva pasa a ser la vigente y la
/// anterior queda en el historial. No cambia la cotización, la venta ni el trámite.
/// </summary>
public sealed partial class ConciliarCotizacionHandler(
    IProcedureInstanceQuoteReconciliationRepository conciliaciones,
    ListarConciliacionesHandler historial,
    TimeProvider reloj,
    ILogger<ConciliarCotizacionHandler> logger)
{
    /// <summary>El mismo tope que exige la base.</summary>
    private const long MontoMaximo = 999_999_999_999;

    /// <returns>El historial ya con la nueva, o un código de <see cref="ConciliacionErrores"/> o <see cref="CotizacionErrores"/>.</returns>
    public async Task<(ReconciliationHistoryDto? Historial, string? Error)> HandleAsync(
        Guid tramiteId, Guid tenantId, Guid actorId, ConciliarCotizacionRequest? pedido, CancellationToken ct)
    {
        if (pedido is null || !TryMonto(pedido.InvoiceAmountCop, out var monto))
            return Rechazo(tramiteId, tenantId, actorId, ConciliacionErrores.MontoInvalido);

        // El id se crea una sola vez: si la transacción se repite, la base reconoce que ya quedó guardada.
        var factura = new FacturaDelOrganismo(
            Guid.CreateVersion7(), tenantId, tramiteId, pedido.QuoteId, pedido.CurrentReconciliationId, monto, actorId, reloj.GetUtcNow());
        var guardado = await conciliaciones.SaveAsync(factura, ct).ConfigureAwait(false);
        if (guardado != ConciliacionGuardado.Guardada)
            return Rechazo(tramiteId, tenantId, actorId, Codigo(guardado));

        Registrada(logger, factura.Id, tramiteId, tenantId, actorId);
        return await historial.HandleAsync(tramiteId, tenantId, ct).ConfigureAwait(false);
    }

    private static bool TryMonto(JsonElement json, out long monto)
    {
        monto = 0;
        return json.ValueKind == JsonValueKind.Number && json.TryGetInt64(out monto) && monto is >= 1 and <= MontoMaximo;
    }

    private static string Codigo(ConciliacionGuardado guardado) => guardado switch
    {
        ConciliacionGuardado.TramiteNoEncontrado => CotizacionErrores.TramiteNoEncontrado,
        ConciliacionGuardado.SoloAprobado => ConciliacionErrores.SoloAprobado,
        ConciliacionGuardado.CotizacionAusente => ConciliacionErrores.CotizacionAusente,
        ConciliacionGuardado.OrganismoNoDisponible => ConciliacionErrores.OrganismoNoDisponible,
        _ => CotizacionErrores.ConflictoConcurrencia,
    };

    private (ReconciliationHistoryDto? Historial, string? Error) Rechazo(Guid tramiteId, Guid tenantId, Guid actorId, string motivo)
    {
        Rechazada(logger, tramiteId, tenantId, actorId, motivo);
        return (null, motivo);
    }

    // Solo identificadores internos y códigos: ni montos ni nombres.
    [LoggerMessage(EventId = 15312, Level = LogLevel.Information,
        Message = "Conciliación {ConciliacionId} del trámite {TramiteId} de {TenantId}: registrada por {ActorId}")]
    private static partial void Registrada(ILogger logger, Guid conciliacionId, Guid tramiteId, Guid tenantId, Guid actorId);

    [LoggerMessage(EventId = 15313, Level = LogLevel.Information,
        Message = "Conciliación del trámite {TramiteId} de {TenantId}: no se registró la de {ActorId}, {Motivo}")]
    private static partial void Rechazada(ILogger logger, Guid tramiteId, Guid tenantId, Guid actorId, string motivo);
}
