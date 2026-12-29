namespace Flit.Comparendos.Domain.Textos;

/// <summary>
/// El nombre de un municipio u organismo para leerlo en un mensaje. Las fuentes lo escriben en mayúsculas y casi siempre sin tilde
/// («MEDELLIN», «CHIA», «LA DORADA»): aquí queda «Medellín», «Chía», «La Dorada». A un texto que ya trae minúsculas solo se le ponen
/// las tildes que le falten («Medellin»).
/// </summary>
public static class NombreLugar
{
    private static readonly HashSet<string> Conectores = new(StringComparer.Ordinal) { "DE", "DEL", "LA", "LAS", "LOS", "EL", "Y", "E", "EN" };

    /// <summary>Palabras de los municipios y departamentos que llevan tilde o eñe, por su forma sin tilde.</summary>
    private static readonly Dictionary<string, string> ConTilde = (
        "Medellín Bogotá Itagüí Chía Cúcuta Popayán Ibagué Montería Calarcá Zipaquirá Ciénaga Sampués Sincé Chocontá Jerónimo Yalí Bolívar Atlántico "
        + "Córdoba Boyacá Caquetá Chocó Vaupés Guainía Quindío Facatativá Fusagasugá Cajicá Tocancipá Gachancipá Sopó Sibaté Ubaté Cáqueza Choachí "
        + "Tuluá Jamundí Guacarí Andalucía Riofrío Alcalá Málaga Vélez Girón Apartadó Chigorodó Necoclí Yolombó Amagá Támesis Jericó Sonsón Sopetrán "
        + "Tarazá Magangué Moniquirá Chiquinquirá Túquerres Villamaría Chinchiná Supía Pácora Génova Tolú Sahagún Cereté Montelíbano Fundación "
        + "Curumaní Chiriguaná Acacías López Gaitán Inírida Mitú Asís Líbano Purificación Garzón Tibú Ábrego Chinácota Unión Andrés Jesús José "
        + "Martín Cristóbal Agustín Nicolás María Río Tránsito Secretaría Inspección Ocaña Nariño Peñol").Split(' ')
        .ToDictionary(TextoNormalizado.De, p => p, StringComparer.Ordinal);

    public static string De(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return string.Empty;
        var limpio = string.Join(' ', texto.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var conMinusculas = limpio.Any(char.IsLower);
        var palabras = limpio.Split(' ');
        for (var i = 0; i < palabras.Length; i++)
            palabras[i] = conMinusculas ? SoloTilde(palabras[i]) : Palabra(palabras[i], primera: i == 0);
        return string.Join(' ', palabras);
    }

    private static string SoloTilde(string palabra) =>
        !ConTilde.TryGetValue(TextoNormalizado.De(palabra), out var correcta) ? palabra
        : char.IsLower(palabra[0]) ? char.ToLowerInvariant(correcta[0]) + correcta[1..]
        : correcta;

    private static string Palabra(string palabra, bool primera)
    {
        // Siglas con punto («D.C.») y códigos con números quedan como vienen.
        if (palabra.Count(c => c == '.') > 1 || palabra.Any(char.IsDigit))
            return palabra;
        var clave = TextoNormalizado.De(palabra);
        if (!primera && Conectores.Contains(clave))
            return palabra.ToLowerInvariant();
        if (ConTilde.TryGetValue(clave, out var correcta))
            return correcta;

        // La primera letra puede venir después de un signo: «(LA».
        var inicio = 0;
        while (inicio < palabra.Length && !char.IsLetter(palabra[inicio]))
            inicio++;
        return inicio == palabra.Length ? palabra
            : string.Concat(palabra.AsSpan(0, inicio), char.ToUpperInvariant(palabra[inicio]).ToString(), palabra[(inicio + 1)..].ToLowerInvariant());
    }
}
