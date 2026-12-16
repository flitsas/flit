using System.Text.RegularExpressions;
using Flit.Flotas.Api.Plataforma;

namespace Flit.Flotas.Api.Modulos.Activos;

/// <summary>Validaciones de entrada compartidas por los endpoints de Activos (mismas reglas que Kyverum).</summary>
internal static partial class Validacion
{
    public const int MaximoFilasPorCarga = 2000;
    public const int MaximoKilometraje = 5_000_000;
    public const decimal MaximoPesos = 99_999_999_999m;
    private static readonly DateOnly Primera = new(1990, 1, 1);

    [GeneratedRegex("^[A-Z0-9]{4,8}$", RegexOptions.CultureInvariant)]
    private static partial Regex FormaPlaca();

    [GeneratedRegex("^[A-HJ-NPR-Z0-9]{17}$", RegexOptions.CultureInvariant)]
    private static partial Regex FormaVin();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,19}$", RegexOptions.CultureInvariant)]
    private static partial Regex FormaCodigo();

    public static string Placa(string? valor, string campo = "placa")
    {
        var placa = Flota.Placas.Normalizar(valor ?? string.Empty);
        return FormaPlaca().IsMatch(placa) ? placa : throw Invalido("La placa no es válida.", campo);
    }

    public static DateOnly Pasado(DateOnly? valor, DateOnly hoy, string campo)
    {
        if (valor is not { } f || f < Primera || f > hoy)
            throw Invalido("La fecha no es válida o es futura.", campo);
        return f;
    }

    public static string? Texto(string? valor, int maximo, string nombre, string campo)
    {
        var t = (valor ?? string.Empty).Trim();
        if (t.Length > maximo)
            throw Invalido($"{nombre} puede tener máximo {maximo} caracteres.", campo);
        return t.Length == 0 ? null : t;
    }

    public static decimal? Pesos(decimal? valor, string campo)
    {
        if (valor is < 0 or > MaximoPesos)
            throw Invalido("El valor no es válido.", campo);
        return valor;
    }

    public static int? Kilometraje(int? valor, string campo)
    {
        if (valor is < 0 or > MaximoKilometraje)
            throw Invalido("El kilometraje no es válido.", campo);
        return valor;
    }

    public static string? Vin(string? valor, string campo = "vin")
    {
        var v = (valor ?? string.Empty).Trim().ToUpperInvariant().Replace(" ", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal);
        if (v.Length == 0)
            return null;
        return FormaVin().IsMatch(v) ? v : throw Invalido("El VIN debe tener 17 caracteres, sin I, O ni Q.", campo);
    }

    /// <summary>Código interno del conductor: con algún número, sin espacios y sin parecer un documento (nunca nombres ni cédulas).</summary>
    public static string? CodigoConductor(string? valor, string campo = "conductor")
    {
        var v = (valor ?? string.Empty).Trim().ToUpperInvariant();
        if (v.Length == 0)
            return null;
        if (!EsCodigoInterno(v))
            throw Invalido("El conductor va por su código interno (con algún número, sin espacios y sin parecer un documento).", campo);
        return v;
    }

    /// <summary>
    /// Código interno: sin espacios (un nombre los tiene), con al menos un número y sin parecer un documento de identidad (cinco o más
    /// cifras seguidas, con o sin separadores, pueden ser una cédula).
    /// </summary>
    public static bool EsCodigoInterno(string v) =>
        FormaCodigo().IsMatch(v) && v.Any(char.IsDigit) && !CincoCifras().IsMatch(v.Replace(".", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal).Replace("_", string.Empty, StringComparison.Ordinal));

    [GeneratedRegex(@"\d{5,}", RegexOptions.CultureInvariant)]
    private static partial Regex CincoCifras();

    public static string Elegir(string? valor, string[] permitidos, string mensaje, string campo) =>
        valor is not null && permitidos.Contains(valor, StringComparer.Ordinal) ? valor : throw Invalido(mensaje, campo);

    public static void Cantidad(int? valor, string campo)
    {
        if (valor is < 0 or > 500)
            throw Invalido("La cantidad no es válida.", campo);
    }

    public static ReglaException Invalido(string mensaje, string campo) => new("VALOR_INVALIDO", mensaje) { Campo = campo };
}
