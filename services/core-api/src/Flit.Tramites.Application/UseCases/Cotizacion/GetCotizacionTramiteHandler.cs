using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.Cotizacion;

/// <summary>
/// HU #15306 — devuelve la cotización guardada en cualquier estado del trámite. No consulta proveedores ni tarifas: un
/// trámite sin cotizar da error, no se calcula al leer.
/// </summary>
public sealed class GetCotizacionTramiteHandler(IProcedureInstanceQuoteRepository cotizaciones)
{
    /// <returns>La cotización, o un código de <see cref="CotizacionErrores"/>.</returns>
    public async Task<(QuoteDto? Cotizacion, string? Error)> HandleAsync(Guid tramiteId, Guid tenantId, CancellationToken ct)
    {
        var leida = await cotizaciones.GetCurrentAsync(tramiteId, tenantId, ct).ConfigureAwait(false);
        if (leida is null)
            return (null, CotizacionErrores.TramiteNoEncontrado);

        return leida.Vigente is null
            ? (null, CotizacionErrores.CotizacionNoEncontrada)
            : (CotizacionSnapshot.Proyectar(leida), null);
    }
}
