using System.Text.RegularExpressions;
using Flit.Comparendos.Api.Modulos.Buzon.Lectura;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Modelo;

namespace Flit.Comparendos.Api.Modulos.Camaras;

/// <summary>
/// DP 2.0 (S3.5): lo que dice el registro de cámaras de un comparendo. Ante la duda se cuentan ubicaciones de más: así nunca sale un «sin
/// autorización» que no sea cierto.
/// </summary>
internal static partial class ReglasCamaras
{
    /// <summary>El registro público empieza en esta fecha: de lo anterior no dice nada.</summary>
    public static readonly DateOnly InicioDelRegistro = new(2018, 12, 10);

    /// <summary>Con una copia más vieja no se afirma nada.</summary>
    public const int DiasDeUso = 30;

    /// <summary>Vacío = no se sabe: el organismo no tiene correspondencia o el hecho es posterior a la copia.</summary>
    public static VeredictoCamara? Evaluar(HechoCamara hecho, IReadOnlyCollection<OrganismoCamara> lugares, IReadOnlyCollection<CamaraAutorizada> suyas, DateOnly corte)
    {
        if (lugares.Count == 0 || hecho.Fecha >= corte)
            return null;
        if (hecho.Fecha < InicioDelRegistro)
            return VeredictoCamara.AnteriorAlRegistro;
        if (suyas.Count == 0)
            return VeredictoCamara.SinRegistro;
        var vigentes = suyas.Where(c => Vigente(c, hecho.Fecha)).ToList();
        if (vigentes.Count == 0)
            return VeredictoCamara.FueraDeVigencia;
        var codigos = Codigos(hecho.Codigo);
        return codigos.Count == 0 || vigentes.Any(c => c.Infracciones.Count == 0 || c.Infracciones.Intersect(codigos).Any())
            ? VeredictoCamara.ConUbicaciones
            : VeredictoCamara.InfraccionNoAutorizada;
    }

    /// <summary>Desde que se aprobó hasta que venció o terminó su prórroga. Una fecha que falta no cierra nada.</summary>
    private static bool Vigente(CamaraAutorizada c, DateOnly dia) =>
        (c.Aprobada is not { } desde || desde <= dia) && (c.Vence is not { } vence || dia <= vence || dia <= c.Prorroga);

    /// <summary>Las ubicaciones de un organismo.</summary>
    public static List<CamaraAutorizada> De(IReadOnlyCollection<OrganismoCamara> lugares, IEnumerable<CamaraAutorizada> camaras)
    {
        var buscados = lugares.Select(l => (Departamento: Normalizar(l.Departamento), Municipio: Normalizar(l.Municipio), Solicitante: Normalizar(l.Solicitante))).ToList();
        return [.. camaras.Where(c => buscados.Any(b => Normalizar(c.Departamento) == b.Departamento
            && (b.Municipio.Length == 0 || MismoMunicipio(Normalizar(c.Municipio), b.Municipio))
            && (b.Solicitante.Length == 0 || Normalizar(c.Solicitante) == b.Solicitante)))];
    }

    /// <summary>«Buga» y «Guadalajara de Buga», «San Pedro» y «San Pedro (Valle)», «Donmatías» y «Don Matías».</summary>
    private static bool MismoMunicipio(string a, string b) =>
        a.Replace(" ", string.Empty, StringComparison.Ordinal) == b.Replace(" ", string.Empty, StringComparison.Ordinal) || Contiene(a, b) || Contiene(b, a);

    private static bool Contiene(string largo, string corto) => largo.StartsWith($"{corto} ", StringComparison.Ordinal) || largo.EndsWith($" {corto}", StringComparison.Ordinal);

    /// <summary>Los códigos de infracción de un texto. El registro trae algunos juntos («C15 - C32») o con su descripción.</summary>
    public static IReadOnlyList<string> Codigos(string? texto) =>
        [.. CodigoInfraccion().Matches((texto ?? string.Empty).ToUpperInvariant()).Select(m => $"{m.Groups[1].Value}{m.Groups[2].Value.PadLeft(2, '0')}")];

    /// <summary>Sin tildes, signos ni mayúsculas.</summary>
    private static string Normalizar(string? texto) => Signos().Replace(ClasificadorReglas.Normalizar(texto), " ").Trim();

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex Signos();

    [GeneratedRegex(@"\b([A-Z])[-. ]?(\d{1,2})\b")]
    private static partial Regex CodigoInfraccion();
}
