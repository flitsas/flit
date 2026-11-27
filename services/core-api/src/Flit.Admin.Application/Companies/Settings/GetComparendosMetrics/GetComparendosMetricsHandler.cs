using Flit.Admin.Domain.Companies.Settings;

namespace Flit.Admin.Application.Companies.Settings.GetComparendosMetrics;

/// <summary>
/// Métricas de comparendos por NIT para las tarjetas del dashboard (HU #14762, Feature #14760, ADR-0094). El flag del producto
/// sale del mismo <see cref="ITenantProductFlags"/> que usa <c>GetActiveModulesHandler</c> (<c>comparendosModuleEnabled</c>):
/// sin el producto no se llama a core-comparendos y la respuesta indica módulo inactivo y sin datos.
/// </summary>
public sealed class GetComparendosMetricsHandler(ITenantProductFlags products, IComparendosMetricsClient client)
{
    /// <exception cref="ComparendosUnavailableException">core-comparendos no respondió (solo si el producto está activo).</exception>
    public async Task<ComparendosMetricsResponse> HandleAsync(Guid tenantId, CancellationToken cancellationToken = default)
    {
        var flags = await products.GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
        if (!flags.Comparendos)
            return new ComparendosMetricsResponse(false, []);

        var items = await client.ListByNitAsync(tenantId, cancellationToken).ConfigureAwait(false);
        return new ComparendosMetricsResponse(true, items);
    }
}
