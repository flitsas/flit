using System.Text.RegularExpressions;
using Flit.Comparendos.Domain.Textos;

namespace Flit.Comparendos.Domain.Dp.Cartas;

/// <summary>
/// Si la fuente dice que un comparendo tiene acuerdo de pago. Con uno, la carta no afirma que falte una facilidad de pago vigente. Ante la duda
/// se da por cierto, también si se incumplió: callar una frase no afirma nada falso; negar un acuerdo que existe, sí.
/// </summary>
public static partial class AcuerdoPago
{
    /// <summary>Estados de cartera del SIMIT con acuerdo de pago (el 12 es cobro coactivo).</summary>
    private static readonly string[] Codigos = ["2", "14", "19"];

    /// <param name="codigoCartera">El del SIMIT. Las fuentes municipales y los comparendos que se cargaron antes de guardarlo no lo traen.</param>
    /// <param name="estadoCartera">El mismo estado en palabras.</param>
    /// <param name="estadoFuente">El estado general, que en algunas fuentes es el de la cartera.</param>
    public static bool Consta(string? codigoCartera, string? estadoCartera, string? estadoFuente) =>
        Codigos.Contains(codigoCartera?.Trim().TrimStart('0')) || LoDice(estadoCartera) || LoDice(estadoFuente);

    private static bool LoDice(string? estado) =>
        TextoNormalizado.De(estado) is var e && e.Contains("ACUERDO", StringComparison.Ordinal) && !LoNiega().IsMatch(e);

    /// <summary>Solo las negaciones del propio acuerdo: «No pagado, con acuerdo de pago» no lo niega.</summary>
    [GeneratedRegex(@"\b(SIN|NO (TIENE|REGISTRA|PRESENTA|HAY|EXISTE))( NINGUN)? ACUERDO", RegexOptions.CultureInvariant)]
    private static partial Regex LoNiega();
}
