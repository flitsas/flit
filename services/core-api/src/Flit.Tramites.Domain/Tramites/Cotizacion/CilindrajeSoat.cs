using System.Globalization;
using System.Text.RegularExpressions;

namespace Flit.Tramites.Domain.Tramites.Cotizacion;

/// <summary>Cilindraje en cm³ del texto que devuelve el RUNT, para buscar el tramo SOAT.</summary>
public static partial class CilindrajeSoat
{
    /// <summary>
    /// Acepta <c>1600</c>, miles (<c>1.600</c> o <c>1,600</c>) y decimales en cero (<c>1600.0</c>). Cualquier otro
    /// formato es ilegible y devuelve null. 0 también es null: el RUNT no informó el cilindraje.
    /// </summary>
    public static int? Leer(string? cilindraje)
    {
        if (cilindraje is null)
            return null;
        if (Entero().IsMatch(cilindraje))
            return Numero(cilindraje);
        if (Miles().IsMatch(cilindraje))
            return Numero(cilindraje.Remove(cilindraje.Length - 4, 1));
        return DecimalesEnCero().IsMatch(cilindraje) ? Numero(cilindraje[..cilindraje.IndexOfAny(['.', ','])]) : null;
    }

    private static int? Numero(string digitos) =>
        int.Parse(digitos, NumberStyles.None, CultureInfo.InvariantCulture) is > 0 and var cc ? cc : null;

    [GeneratedRegex(@"\A[0-9]{1,5}\z")]
    private static partial Regex Entero();

    [GeneratedRegex(@"\A[0-9]{1,2}[.,][0-9]{3}\z")]
    private static partial Regex Miles();

    [GeneratedRegex(@"\A[0-9]{1,5}[.,]0{1,2}\z")]
    private static partial Regex DecimalesEnCero();
}
