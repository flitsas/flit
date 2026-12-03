using System.Globalization;

namespace Flit.Admin.Application.Companies.Settings.GetComparendosMetrics;

/// <summary>Filtros de un listado por NIT tal como llegan en el query (HU #14758). Sin interpretar.</summary>
public sealed record ComparendosNitFilterQuery(string? Q = null, string? From = null, string? To = null, IReadOnlyList<string>? Status = null, IReadOnlyList<string>? Office = null);

/// <summary>Filtros interpretados; vacío = sin filtro. Fechas inclusivas.</summary>
public sealed record ComparendosNitFilter(string? Q = null, DateOnly? From = null, DateOnly? To = null, IReadOnlyList<string>? Statuses = null, IReadOnlyList<string>? Offices = null)
{
    public static ComparendosNitFilter None { get; } = new();

    /// <exception cref="ComparendosInvalidFilterException">Fecha inválida (no yyyy-MM-dd) o <c>from</c> mayor que <c>to</c>.</exception>
    public static ComparendosNitFilter Parse(ComparendosNitFilterQuery? query)
    {
        if (query is null)
            return None;
        var from = ParseDate(query.From, "from");
        var to = ParseDate(query.To, "to");
        if (from > to)
            throw new ComparendosInvalidFilterException("La fecha 'from' no puede ser mayor que 'to'.");
        return new ComparendosNitFilter(Clean(query.Q), from, to, Split(query.Status), Split(query.Office));
    }

    /// <summary>Parámetro repetible: cada ocurrencia es un valor tal cual (la coma no separa); recorta, descarta vacíos y repetidos; <c>null</c> si no queda nada.</summary>
    private static List<string>? Split(IReadOnlyList<string>? v)
    {
        var l = v?.Select(x => x?.Trim() ?? string.Empty).Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        return l is { Count: > 0 } ? l : null;
    }

    private static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    private static DateOnly? ParseDate(string? v, string name)
    {
        if (string.IsNullOrWhiteSpace(v))
            return null;
        return DateOnly.TryParseExact(v.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : throw new ComparendosInvalidFilterException($"La fecha '{name}' debe tener el formato yyyy-MM-dd.");
    }
}

/// <summary>Valores distintos del NIT (sin filtros) para llenar los selectores.</summary>
public sealed record ComparendosNitFilterOptions(IReadOnlyList<string> Statuses, IReadOnlyList<string> Offices)
{
    public static ComparendosNitFilterOptions Empty { get; } = new([], []);
}

/// <summary>Filtro inválido: fecha mal formada o rango invertido. Sale como 400 <c>invalid_filter</c>.</summary>
public sealed class ComparendosInvalidFilterException : Exception
{
    public ComparendosInvalidFilterException(string message)
        : base(message)
    {
    }

    public ComparendosInvalidFilterException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public ComparendosInvalidFilterException()
    {
    }
}
