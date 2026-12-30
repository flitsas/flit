using System.Globalization;
using System.Text.RegularExpressions;
using Flit.Admin.Domain.Plataforma.OtTariff;

namespace Flit.Infrastructure.Documents.OtTariffs;

/// <summary>
/// Lee valores en pesos sin centavos (contrato §3.3). Nunca redondea ni adivina separadores:
/// lo que no encaja se rechaza con su motivo.
/// </summary>
internal static partial class OtTariffMoney
{
    private const long Max = OtTariffTemplateCatalog.MaxAmountCop;

    /// <summary>Distancia a un entero que se atribuye a ruido de coma flotante de Excel.</summary>
    private const decimal FloatNoise = 0.005m;

    private const int MaxTextLength = 60;

    /// <summary>Celda numérica: el XML usa punto decimal y a veces exponente.</summary>
    public static string? FromNumber(string raw, out long amount)
    {
        amount = 0;
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var approximate)
            || double.IsNaN(approximate))
        {
            return OtTariffIssueReasons.NoNumerico;
        }

        if (approximate > Max + 1d)
            return OtTariffIssueReasons.FueraDeRango;
        if (approximate < -1d)
            return OtTariffIssueReasons.Negativo;
        if (!decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            return OtTariffIssueReasons.NoNumerico;

        var rounded = decimal.Round(value, 0, MidpointRounding.AwayFromZero);
        if (rounded < 0)
            return OtTariffIssueReasons.Negativo;
        if (Math.Abs(value - rounded) >= FloatNoise)
            return value < 0 ? OtTariffIssueReasons.Negativo : OtTariffIssueReasons.ConCentavos;
        if (rounded > Max)
            return OtTariffIssueReasons.FueraDeRango;

        amount = (long)rounded;
        return null;
    }

    /// <summary>Celda de texto: dígitos, o miles con un solo separador y decimales solo si son cero.</summary>
    public static string? FromText(string raw, out long amount)
    {
        amount = 0;
        var text = string.Concat(raw.Where(c => c != '$' && !char.IsWhiteSpace(c)));
        if (text.Length is 0 or > MaxTextLength)
            return OtTariffIssueReasons.NoNumerico;

        var negative = text[0] == '-';
        var match = AmountRegex().Match(negative ? text[1..] : text);
        if (!match.Success)
            return OtTariffIssueReasons.NoNumerico;
        if (negative)
            return OtTariffIssueReasons.Negativo;

        var digits = match.Groups["entero"].Value
            .Replace(".", string.Empty, StringComparison.Ordinal)
            .Replace(",", string.Empty, StringComparison.Ordinal);
        if (!long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out amount) || amount > Max)
        {
            amount = 0;
            return OtTariffIssueReasons.FueraDeRango;
        }

        return null;
    }

    [GeneratedRegex(
        @"^(?:(?<entero>[0-9]+)|(?<entero>[0-9]{1,3}(?:\.[0-9]{3})+)(?:,0+)?|(?<entero>[0-9]{1,3}(?:,[0-9]{3})+)(?:\.0+)?)$",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 250)]
    private static partial Regex AmountRegex();
}
