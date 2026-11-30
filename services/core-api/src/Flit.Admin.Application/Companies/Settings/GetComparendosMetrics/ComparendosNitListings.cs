using Flit.Admin.Domain.Companies.Settings;

namespace Flit.Admin.Application.Companies.Settings.GetComparendosMetrics;

/// <summary>NIT al que pertenece un listado (HU #14758).</summary>
public sealed record ComparendosNitHeader(Guid NitId, string DocumentType, string Nit, string BusinessName);

/// <summary>Un comparendo del NIT. <see cref="ImposedOn"/> en <c>yyyy-MM-dd</c>.</summary>
public sealed record NitComparendoItem(
    Guid Id,
    string Number,
    string? ImposedOn,
    string? Plate,
    string? InfractionCode,
    string? InfractionDescription,
    string? TransitOffice,
    string? LegalStatus,
    decimal Value);

/// <summary>Una resolución del NIT. <see cref="Date"/> en <c>yyyy-MM-dd</c>.</summary>
public sealed record NitResolutionItem(
    Guid Id,
    string Number,
    string? Date,
    string? Type,
    string? SourceComparendoNumber,
    string? Secretaria,
    string? SourceStatus,
    decimal? Value);

/// <summary>Una página de un listado por NIT tal como la entrega core-comparendos.</summary>
public sealed record ComparendosNitPage<T>(ComparendosNitHeader Nit, IReadOnlyList<T> Items, int Total, int Page, int PageSize, ComparendosNitFilterOptions? FilterOptions = null, decimal TotalValue = 0m);

/// <summary>
/// Respuesta de <c>GET /api/v1/analytics/comparendos-metrics/{nitId}/comparendos|resoluciones</c>. Sin el producto:
/// <see cref="ModuleEnabled"/> falso, sin NIT y sin filas.
/// </summary>
public sealed record ComparendosNitListingResponse<T>(bool ModuleEnabled, ComparendosNitHeader? Nit, IReadOnlyList<T> Items, int Total, int Page, int PageSize, ComparendosNitFilterOptions FilterOptions, decimal TotalValue = 0m);

/// <summary>
/// Puerto hacia core-comparendos para los listados detrás de las tarjetas (HU #14758, ADR-0094). Un NIT inexistente, eliminado o de otra
/// empresa sale como <see cref="ComparendosNitNotFoundException"/>; cualquier otro fallo, como <see cref="ComparendosUnavailableException"/>.
/// </summary>
public interface IComparendosNitListingsClient
{
    Task<ComparendosNitPage<NitComparendoItem>> ListComparendosAsync(Guid tenantId, Guid nitId, int page, int pageSize, ComparendosNitFilter? filter, CancellationToken cancellationToken = default);

    Task<ComparendosNitPage<NitResolutionItem>> ListResolutionsAsync(Guid tenantId, Guid nitId, int page, int pageSize, ComparendosNitFilter? filter, CancellationToken cancellationToken = default);
}

/// <summary>El NIT no existe para la empresa (inexistente, dado de baja o de otra empresa).</summary>
public sealed class ComparendosNitNotFoundException : Exception
{
    public ComparendosNitNotFoundException(string message)
        : base(message)
    {
    }

    public ComparendosNitNotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public ComparendosNitNotFoundException()
    {
    }
}

/// <summary>
/// Listados de comparendos y resoluciones de un NIT (HU #14758). Mismo flag de producto que las tarjetas: sin Gestión de Comparendos
/// no se llama a core-comparendos. Tamaños de página 10, 20, 30 o 50 (otro valor: 10); página menor que 1: 1.
/// </summary>
public sealed class GetComparendosNitListingsHandler(ITenantProductFlags products, IComparendosNitListingsClient client)
{
    private static readonly int[] PageSizes = [10, 20, 30, 50];

    public static int NormalizePageSize(int pageSize) => Array.IndexOf(PageSizes, pageSize) >= 0 ? pageSize : PageSizes[0];

    /// <exception cref="ComparendosInvalidFilterException">Fecha inválida o <c>from</c> mayor que <c>to</c>.</exception>
    /// <exception cref="ComparendosNitNotFoundException">El NIT no existe para la empresa.</exception>
    /// <exception cref="ComparendosUnavailableException">core-comparendos no respondió.</exception>
    public async Task<ComparendosNitListingResponse<NitComparendoItem>> ListComparendosAsync(Guid tenantId, Guid nitId, int page, int pageSize, ComparendosNitFilterQuery? filter, CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        pageSize = NormalizePageSize(pageSize);
        var parsed = ComparendosNitFilter.Parse(filter);
        if (!(await products.GetAsync(tenantId, cancellationToken).ConfigureAwait(false)).Comparendos)
            return new ComparendosNitListingResponse<NitComparendoItem>(false, null, [], 0, page, pageSize, ComparendosNitFilterOptions.Empty);

        var p = await client.ListComparendosAsync(tenantId, nitId, page, pageSize, parsed, cancellationToken).ConfigureAwait(false);
        return new ComparendosNitListingResponse<NitComparendoItem>(true, p.Nit, p.Items, p.Total, p.Page, p.PageSize, p.FilterOptions ?? ComparendosNitFilterOptions.Empty, p.TotalValue);
    }

    /// <exception cref="ComparendosInvalidFilterException">Fecha inválida o <c>from</c> mayor que <c>to</c>.</exception>
    /// <exception cref="ComparendosNitNotFoundException">El NIT no existe para la empresa.</exception>
    /// <exception cref="ComparendosUnavailableException">core-comparendos no respondió.</exception>
    public async Task<ComparendosNitListingResponse<NitResolutionItem>> ListResolutionsAsync(Guid tenantId, Guid nitId, int page, int pageSize, ComparendosNitFilterQuery? filter, CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        pageSize = NormalizePageSize(pageSize);
        var parsed = ComparendosNitFilter.Parse(filter);
        if (!(await products.GetAsync(tenantId, cancellationToken).ConfigureAwait(false)).Comparendos)
            return new ComparendosNitListingResponse<NitResolutionItem>(false, null, [], 0, page, pageSize, ComparendosNitFilterOptions.Empty);

        var p = await client.ListResolutionsAsync(tenantId, nitId, page, pageSize, parsed, cancellationToken).ConfigureAwait(false);
        return new ComparendosNitListingResponse<NitResolutionItem>(true, p.Nit, p.Items, p.Total, p.Page, p.PageSize, p.FilterOptions ?? ComparendosNitFilterOptions.Empty, p.TotalValue);
    }
}
