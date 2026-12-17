using System.Text.RegularExpressions;

namespace Flit.Flotas.Api.Modulos.Flota;

/// <summary>
/// Placas de vehículos colombianos: particulares, motos, remolques y diplomáticas. Port de <c>shared/placas.ts</c> de Kyverum
/// (ADR-0102). Función pura, sin acceso a datos.
/// </summary>
public static partial class Placas
{
    /// <summary>Tope de placas por solicitud de alta.</summary>
    public const int MaximoPorSolicitud = 5000;

    [GeneratedRegex(@"^[A-Z]{3}[0-9]{2}[A-Z0-9]$|^[A-Z][0-9]{4,5}$|^[A-Z]{2}[0-9]{4}$|^[A-Z]{3}[0-9]{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex FormaDePlaca();

    /// <summary>Abreviaturas con forma de placa antigua de moto (tres letras y dos números) que no lo son.</summary>
    [GeneratedRegex(@"^(ENE|FEB|MAR|ABR|MAY|JUN|JUL|AGO|SEP|SET|OCT|NOV|DIC|RTM|MOD|INT|SOA|VEN|TOT|COD|REF|NUM|NRO|ANO)\d{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex Abreviatura();

    /// <summary>«DEF-456» y «ghi 789» se leen como una sola placa.</summary>
    [GeneratedRegex(@"\b([A-Z]{3})[\s-]+(\d{2,3}[A-Z]?)\b", RegexOptions.CultureInvariant)]
    private static partial Regex PartidaPorSeparador();

    [GeneratedRegex(@"[^A-Z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex Separadores();

    public static bool EsPlaca(string texto) => FormaDePlaca().IsMatch(texto) && !Abreviatura().IsMatch(texto);

    /// <summary>Forma canónica: mayúsculas sin espacios ni guiones. No valida.</summary>
    public static string Normalizar(string placa) =>
        Separadores().Replace(placa.ToUpperInvariant(), string.Empty);

    /// <summary>
    /// Lee una lista de placas escrita o pegada: las placas sin repetir, lo que no es placa (para decirlo a quien la carga) y
    /// cuántas venían repetidas.
    /// </summary>
    public static PlacasLeidas Leer(string texto)
    {
        ArgumentNullException.ThrowIfNull(texto);
        var unido = PartidaPorSeparador().Replace(texto.ToUpperInvariant(), "$1$2");
        var placas = new List<string>();
        var vistas = new HashSet<string>(StringComparer.Ordinal);
        var descartes = new List<string>();
        var repetidas = 0;
        foreach (var pieza in Separadores().Split(unido).Where(p => p.Length > 0))
        {
            if (!EsPlaca(pieza))
            {
                if (!descartes.Contains(pieza, StringComparer.Ordinal))
                    descartes.Add(pieza);
                continue;
            }

            if (vistas.Add(pieza))
                placas.Add(pieza);
            else
                repetidas++;
        }

        return new PlacasLeidas(placas, descartes, repetidas);
    }
}

/// <summary>Resultado de <see cref="Placas.Leer"/>.</summary>
public sealed record PlacasLeidas(IReadOnlyList<string> Placas, IReadOnlyList<string> Descartes, int Repetidas);
