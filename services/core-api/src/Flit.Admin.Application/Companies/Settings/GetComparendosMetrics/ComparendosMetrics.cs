namespace Flit.Admin.Application.Companies.Settings.GetComparendosMetrics;

/// <summary>
/// Métricas de comparendos y resoluciones de un NIT monitoreado de la empresa (HU #14762, ADR-0094). Los valores son pesos
/// como decimal; las resoluciones llegan en 0 mientras Comparendos no tenga su modelo (HU #14757).
/// </summary>
public sealed record NitComparendosMetrics(
    Guid NitId,
    string DocumentType,
    string Nit,
    string BusinessName,
    decimal ComparendosValue,
    int ComparendosCount,
    decimal ResolutionsValue,
    int ResolutionsCount);

/// <summary>
/// Respuesta de <c>GET /api/v1/analytics/comparendos-metrics</c>. <see cref="ModuleEnabled"/> en falso significa que la empresa
/// no tiene Gestión de Comparendos: <see cref="Items"/> va vacío y la pantalla no muestra las tarjetas.
/// </summary>
public sealed record ComparendosMetricsResponse(bool ModuleEnabled, IReadOnlyList<NitComparendosMetrics> Items);

/// <summary>
/// Puerto hacia core-comparendos (gRPC, ADR-0094). Lo implementa <c>Flit.Api</c>. Cualquier fallo de la llamada (servicio caído,
/// sin configurar, sin permiso, deadline) sale como <see cref="ComparendosUnavailableException"/>.
/// </summary>
public interface IComparendosMetricsClient
{
    Task<IReadOnlyList<NitComparendosMetrics>> ListByNitAsync(Guid tenantId, CancellationToken cancellationToken = default);
}

/// <summary>core-comparendos no pudo responder las métricas. El dashboard lo muestra como error controlado, sin tumbar el resto.</summary>
public sealed class ComparendosUnavailableException : Exception
{
    public ComparendosUnavailableException(string message)
        : base(message)
    {
    }

    public ComparendosUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public ComparendosUnavailableException()
    {
    }
}
