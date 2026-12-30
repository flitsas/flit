using System.Globalization;
using System.Text;

namespace Flit.Admin.Domain.Plataforma.VehicleTariff;

/// <summary>
/// Normaliza códigos y etiquetas de clase (Trim, mayúsculas, sin tildes) para el
/// catálogo canónico y los mapas RUNT / organismo. HU #15289.
/// </summary>
public static class VehicleTariffClassText
{
    public static readonly HashSet<string> ForbiddenTariffCodes = new(StringComparer.Ordinal)
    {
        "CAR", "MOTORCYCLE", "TRAILER",
    };

    /// <summary>
    /// Un salto de línea o un U+0000 en medio del texto no es un nombre: se rechaza en vez de limpiarse,
    /// porque dos etiquetas distintas quedarían iguales. PostgreSQL, además, no admite U+0000.
    /// </summary>
    public static bool HasControlCharacters(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Any(char.IsControl);
    }

    public static string Normalize(string? raw)
    {
        var value = (raw ?? string.Empty).Trim();
        if (value.Length == 0)
            return string.Empty;

        var decomposed = value.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                sb.Append(ch);
        }

        var folded = sb.ToString().Normalize(NormalizationForm.FormC).ToUpperInvariant();
        folded = folded
            .Replace('Á', 'A').Replace('É', 'E').Replace('Í', 'I').Replace('Ó', 'O').Replace('Ú', 'U')
            .Replace('Ü', 'U').Replace('Ñ', 'N');
        return string.Join(' ', folded.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
