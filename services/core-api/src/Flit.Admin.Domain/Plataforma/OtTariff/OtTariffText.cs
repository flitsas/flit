namespace Flit.Admin.Domain.Plataforma.OtTariff;

/// <summary>Recorte seguro de textos del tarifario antes de guardarlos (SP-16).</summary>
public static class OtTariffText
{
    /// <summary>
    /// Recorta a <paramref name="max"/> unidades UTF-16 sin partir un par sustituto (medio emoji no se
    /// puede codificar en UTF-8) y quita U+0000, que PostgreSQL no admite.
    /// </summary>
    public static string Truncate(string value, int max)
    {
        ArgumentNullException.ThrowIfNull(value);

        var clean = value.Replace("\0", string.Empty, StringComparison.Ordinal);
        if (clean.Length <= max)
            return clean;
        return clean[..(char.IsHighSurrogate(clean[max - 1]) ? max - 1 : max)];
    }

    /// <summary>Sin U+0000 ni espacios en los extremos.</summary>
    public static string Clean(string? value) =>
        (value ?? string.Empty).Replace("\0", string.Empty, StringComparison.Ordinal).Trim();

    /// <summary>
    /// Como <see cref="Clean"/>, y con cualquier espacio en blanco repetido reducido a uno: dos textos que
    /// se ven iguales no deben contar como cobros distintos.
    /// </summary>
    public static string SingleSpaced(string? value) =>
        string.Join(' ', Clean(value).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
