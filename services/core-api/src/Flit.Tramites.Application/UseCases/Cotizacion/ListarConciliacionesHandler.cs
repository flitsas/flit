using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;

namespace Flit.Tramites.Application.UseCases.Cotizacion;

/// <summary>HU #15312 — historial de conciliaciones de un trámite y si admite otra. Se puede leer en cualquier estado.</summary>
public sealed class ListarConciliacionesHandler(IProcedureInstanceQuoteReconciliationRepository conciliaciones)
{
    /// <returns>El historial, o <see cref="CotizacionErrores.TramiteNoEncontrado"/>.</returns>
    public async Task<(ReconciliationHistoryDto? Historial, string? Error)> HandleAsync(Guid tramiteId, Guid tenantId, CancellationToken ct)
    {
        var leidas = await conciliaciones.GetHistoryAsync(tramiteId, tenantId, ct).ConfigureAwait(false);
        return leidas is null ? (null, CotizacionErrores.TramiteNoEncontrado) : (Proyectar(tramiteId, leidas), null);
    }

    internal static ReconciliationHistoryDto Proyectar(Guid tramiteId, ConciliacionesDelTramite leidas)
    {
        var motivo = MotivoDeBloqueo(leidas);
        return new ReconciliationHistoryDto(
            tramiteId,
            motivo is null,
            motivo,
            leidas.Cotizacion is { } c ? new ReconciliationQuoteDto(c.Id, c.CotizadaEn, c.OrganismoCop) : null,
            [.. leidas.Historial.Select(r => Item(r, leidas.Cotizacion?.Id))]);
    }

    /// <summary>En el mismo orden en que se rechaza el registro.</summary>
    private static string? MotivoDeBloqueo(ConciliacionesDelTramite leidas) => leidas switch
    {
        { Estado: not TramiteEstado.Aprobado } => ConciliacionErrores.SoloAprobado,
        { Cotizacion: null } => ConciliacionErrores.CotizacionAusente,
        { Cotizacion.OrganismoCop: null } => ConciliacionErrores.OrganismoNoDisponible,
        _ => null,
    };

    private static ReconciliationItemDto Item(ConciliacionRegistrada registrada, Guid? cotizacionVigente) => new(
        registrada.Datos.Id,
        registrada.Datos.QuoteId,
        registrada.Datos.InvoiceAmountCop,
        registrada.Datos.QuotedOrganismAmountCop,
        registrada.Datos.DifferenceCop,
        registrada.Datos.IsCurrent,
        registrada.Datos.QuoteId == cotizacionVigente,
        registrada.Datos.ReconciledAt,
        registrada.Autor);
}
