using System.Globalization;
using System.Text;

namespace Flit.Tramites.Application.UseCases.Consultations;

/// <summary>
/// Nombre del conductor ya separado en sus cuatro componentes. Los cuatro campos son
/// no-nulos (cadena vacía cuando el RUNT no tiene ese componente, p. ej. una persona con un
/// solo nombre o un solo apellido).
/// </summary>
public sealed record DriverNames(string FirstName, string SecondName, string FirstLastName, string SecondLastName)
{
    public static readonly DriverNames Empty = new(string.Empty, string.Empty, string.Empty, string.Empty);

    /// <summary>Se resolvió algo utilizable. Un apellido sin nombre (o al revés) sigue sirviendo.</summary>
    public bool HasAny => FirstName.Length > 0 || FirstLastName.Length > 0;

    /// <summary>Nombres de pila juntos ("JOSE GABRIEL JAIME").</summary>
    public string GivenNames => DriverNameResolver.JoinWords(FirstName, SecondName);

    /// <summary>Apellidos juntos ("CARDENAS GUTIERREZ") — el <c>person_last_name</c> histórico.</summary>
    public string Surnames => DriverNameResolver.JoinWords(FirstLastName, SecondLastName);

    public string FullName => DriverNameResolver.JoinWords(FirstName, SecondName, FirstLastName, SecondLastName);
}

/// <summary>
/// Resuelve el nombre del conductor a partir de lo que entrega cada proveedor de RUNT, para que
/// <c>kyverum_runt_conductor</c> y <c>verifik_conductor</c> hidraten exactamente los mismos campos.
/// </summary>
/// <remarks>
/// <para><b>Por qué existe:</b> el RUNT empezó a enmascarar los campos de nombre "de display"
/// (Kyverum los devuelve como <c>"S****L C****S G****Z"</c> en <c>persona.nombres</c>/<c>apellidos</c>)
/// y a publicar los reales en campos desglosados (<c>identidad</c>, <c>persona.primerNombre</c>, …).
/// Leer los enmascarados dejaba el nombre del actor en basura: el front les quita los asteriscos al
/// sanear el campo y terminaba guardando "SL CS GZ". Por eso <see cref="Clean"/> descarta cualquier
/// valor con <c>*</c> en vez de intentar limpiarlo — un nombre enmascarado no es un nombre.</para>
/// <para>El orden de preferencia es siempre el mismo: campos desglosados del proveedor → campos
/// combinados → separación heurística del nombre completo (último recurso). Portado del arreglo
/// equivalente de la v1 (<c>driverNameResolver.ts</c>) para que ambas versiones partan igual.</para>
/// </remarks>
public static class DriverNameResolver
{
    /// <summary>
    /// Partículas que no forman un apellido/nombre por sí solas: se pegan a la palabra siguiente
    /// ("DE JESUS", "DE LA CRUZ"). Sin esto, "HECTOR DE JESUS CARDENAS LARREA" se parte mal.
    /// </summary>
    private static readonly string[] Particles = ["DE", "DEL", "LA", "LAS", "LOS"];

    /// <summary>
    /// "SAN"/"SANTA" también se pegan a la palabra siguiente ("SAN MARTIN"), salvo como primera palabra
    /// de un nombre completo, donde sería un nombre de pila.
    /// </summary>
    private static readonly string[] SaintParticles = ["SAN", "SANTA"];

    /// <summary>
    /// Normaliza un valor del proveedor: mayúsculas, sin espacios redundantes. Devuelve vacío si
    /// el valor viene enmascarado (contiene <c>*</c>) — es inservible para formularios y documentos,
    /// y propagarlo es peor que no tener el dato.
    /// </summary>
    public static string Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var normalized = string.Join(' ', value.Trim().ToUpperInvariant()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        return normalized.Contains('*', StringComparison.Ordinal) ? string.Empty : normalized;
    }

    /// <summary>
    /// Resuelve desde los cuatro campos desglosados del proveedor (Kyverum: <c>identidad</c> o
    /// <c>persona</c>). Es la ruta preferida: no adivina nada.
    /// </summary>
    public static DriverNames FromParts(
        string? firstName, string? secondName, string? firstLastName, string? secondLastName)
    {
        var names = new DriverNames(
            Clean(firstName), Clean(secondName), Clean(firstLastName), Clean(secondLastName));

        return names.HasAny ? names : DriverNames.Empty;
    }

    /// <summary>
    /// Resuelve desde los campos combinados de Verifik: <c>firstName</c> trae TODOS los nombres de
    /// pila ("JOSE GABRIEL JAIME") y <c>lastName</c> todos los apellidos. <c>primerApellido</c> y
    /// <c>segundoApellido</c> solo llegan en algunas respuestas; cuando están, mandan ellos, y si no
    /// se agrupan los apellidos respetando partículas.
    /// </summary>
    public static DriverNames FromCombined(
        string? givenNames, string? surnames, string? firstLastName = null, string? secondLastName = null)
    {
        var given = GroupWords(Clean(givenNames), startsWithGivenName: true);

        var explicitFirstLast = Clean(firstLastName);
        var (first, second) = explicitFirstLast.Length > 0
            ? (explicitFirstLast, Clean(secondLastName))
            : SplitSurnames(GroupWords(Clean(surnames), startsWithGivenName: false));

        var names = new DriverNames(
            given.Count > 0 ? given[0] : string.Empty,
            given.Count > 1 ? string.Join(' ', given.Skip(1)) : string.Empty,
            first,
            second);

        return names.HasAny ? names : DriverNames.Empty;
    }

    /// <summary>
    /// Último recurso: separa un nombre completo sin ninguna pista del proveedor. Se agrupa por
    /// partículas y luego se reparte con la convención colombiana — con tres grupos se asume un
    /// nombre y dos apellidos ("SAMUEL CARDENAS GUTIERREZ"), y de cuatro en adelante los dos últimos
    /// grupos son los apellidos y todo lo anterior son nombres.
    /// </summary>
    public static DriverNames FromFullName(string? fullName)
    {
        var groups = GroupWords(Clean(fullName), startsWithGivenName: true);

        return groups.Count switch
        {
            0 => DriverNames.Empty,
            1 => new DriverNames(groups[0], string.Empty, string.Empty, string.Empty),
            2 => new DriverNames(groups[0], string.Empty, groups[1], string.Empty),
            3 => new DriverNames(groups[0], string.Empty, groups[1], groups[2]),
            _ => new DriverNames(
                groups[0],
                string.Join(' ', groups.Skip(1).Take(groups.Count - 3)),
                groups[^2],
                groups[^1]),
        };
    }

    /// <summary>
    /// Nombre completo a publicar: el del proveedor si es utilizable, y si viene vacío o enmascarado
    /// se recompone desde los componentes ya resueltos. Evita propagar un <c>fullName</c> inservible
    /// cuando los desglosados sí llegaron bien.
    /// </summary>
    public static string ResolveFullName(string? providerFullName, DriverNames names)
    {
        var cleaned = Clean(providerFullName);
        return cleaned.Length > 0 ? cleaned : names.FullName;
    }

    /// <summary>
    /// Bug #15211 — algunos proveedores entregan los apellidos desglosados RECORTADOS ("GOMEZ RESTREPO")
    /// mientras el nombre completo sí los trae enteros ("... GOMEZ RESTREPO DE LA CRUZ"). Si el
    /// nombre completo empieza por los nombres de pila y sigue con los apellidos resueltos pero es más
    /// largo, los apellidos son todo ese resto. En cualquier otro caso se devuelve <paramref name="names"/>.
    /// </summary>
    /// <remarks>
    /// Reparto: si lo que sobra empieza por partícula, los apellidos ya resueltos forman el primer apellido
    /// (compuesto) y lo sobrante el segundo; si no, es ambiguo: se conserva el primero y lo sobrante se suma
    /// al segundo, sin perder palabras.
    /// </remarks>
    public static DriverNames CompleteSurnames(DriverNames names, string? fullName)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (names.FirstName.Length == 0 || names.FirstLastName.Length == 0)
            return names;

        var words = Words(Clean(fullName));
        var given = Words(names.GivenNames);
        var surnames = Words(names.Surnames);
        var known = given.Length + surnames.Length;
        if (words.Length <= known
            || !words.Take(known).Select(Fold).SequenceEqual(given.Concat(surnames).Select(Fold), StringComparer.Ordinal))
        {
            return names;
        }

        var extra = words.Skip(known).ToArray();
        string first, second;
        if (IsParticle(surnames[^1]))
        {
            // El recorte cayó en medio de una partícula ("... DE LA"): se reagrupa todo el resto.
            (first, second) = SplitSurnames(
                GroupWords(string.Join(' ', words.Skip(given.Length)), startsWithGivenName: false));
        }
        else if (IsParticle(extra[0]))
        {
            first = string.Join(' ', words.Skip(given.Length).Take(surnames.Length));
            second = string.Join(' ', extra);
        }
        else
        {
            first = names.FirstLastName;
            second = JoinWords(names.SecondLastName, string.Join(' ', extra));
        }

        return names with { FirstLastName = first, SecondLastName = second };
    }

    /// <summary>
    /// Ajusta un desglose al nombre completo guardado. Devuelve el desglose escrito con las palabras de
    /// <paramref name="fullName"/> (conserva tildes y mayúsculas del dato guardado), o <c>null</c> si no es
    /// coherente: nombres + apellidos deben ser exactamente ese nombre, sin distinguir tildes ni mayúsculas.
    /// </summary>
    public static DriverNames? AlignToFullName(DriverNames names, string? fullName)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (names.FirstName.Length == 0 || names.FirstLastName.Length == 0)
            return null;

        var completed = CompleteSurnames(names, fullName);
        var words = Words(fullName);
        string[] parts = [completed.FirstName, completed.SecondName, completed.FirstLastName, completed.SecondLastName];
        if (!words.Select(Fold).SequenceEqual(parts.SelectMany(Words).Select(Fold), StringComparer.Ordinal))
            return null;

        var offset = 0;
        var aligned = parts.Select(part =>
        {
            var count = Words(part).Length;
            var slice = string.Join(' ', words.Skip(offset).Take(count));
            offset += count;
            return slice;
        }).ToArray();

        return new DriverNames(aligned[0], aligned[1], aligned[2], aligned[3]);
    }

    /// <summary>
    /// Hidrata los campos de nombre, idénticos para los dos proveedores. <c>person_first_name</c> es
    /// el PRIMER nombre (no todos los de pila) y <c>person_last_name</c> se conserva con los dos
    /// apellidos juntos, que es lo que consume la ficha del actor. Los componentes vacíos no se
    /// hidratan: un campo ausente y uno en blanco significan lo mismo aguas abajo.
    /// </summary>
    public static void AddHydratedNames(List<HydratedField> fields, DriverNames names, string fullName)
    {
        Add(fields, "person_full_name", fullName);
        Add(fields, "person_first_name", names.FirstName);
        Add(fields, "person_second_name", names.SecondName);
        Add(fields, "person_first_last_name", names.FirstLastName);
        Add(fields, "person_second_last_name", names.SecondLastName);
        Add(fields, "person_last_name", names.Surnames);
    }

    private static void Add(List<HydratedField> fields, string key, string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            fields.Add(new HydratedField(key, value, null));
    }

    internal static string JoinWords(params string[] parts) =>
        string.Join(' ', parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    /// <summary>
    /// Agrupa palabras pegando las partículas a la siguiente: "DE JESUS CARDENAS" → ["DE JESUS", "CARDENAS"].
    /// Una partícula final sin palabra que la siga se queda como grupo propio (dato malformado, no se pierde).
    /// </summary>
    /// <param name="value">Texto a agrupar.</param>
    /// <param name="startsWithGivenName">
    /// El texto empieza por un nombre de pila: un "SAN"/"SANTA" inicial no se pega a lo que sigue.
    /// </param>
    public static IReadOnlyList<string> GroupWords(string? value, bool startsWithGivenName)
    {
        var groups = new List<string>();
        var words = Words(value);

        var current = new List<string>();
        for (var i = 0; i < words.Length; i++)
        {
            current.Add(words[i]);
            var glues = IsParticle(words[i])
                || (SaintParticles.Contains(words[i], StringComparer.OrdinalIgnoreCase)
                    && (i > 0 || !startsWithGivenName));
            if (!glues)
            {
                groups.Add(string.Join(' ', current));
                current.Clear();
            }
        }

        if (current.Count > 0)
            groups.Add(string.Join(' ', current));

        return groups;
    }

    private static bool IsParticle(string word) => Particles.Contains(word, StringComparer.OrdinalIgnoreCase);

    private static string[] Words(string? value) =>
        (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// Forma de comparación: mayúsculas y sin tildes (la Ñ equivale a N). Con tabla explícita porque el
    /// servicio corre con <c>InvariantGlobalization</c>, donde <c>Normalize</c> no descompone.
    /// </summary>
    private static string Fold(string value)
    {
        var folded = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            // Tildes ya descompuestas (marca combinante aparte).
            if (char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;

            var upper = char.ToUpperInvariant(c);
            var index = Accented.IndexOf(upper, StringComparison.Ordinal);
            folded.Append(index < 0 ? upper : Unaccented[index]);
        }

        return folded.ToString();
    }

    private const string Accented = "ÁÀÄÂÃÉÈËÊÍÌÏÎÓÒÖÔÕÚÙÜÛÑÇ";
    private const string Unaccented = "AAAAAEEEEIIIIOOOOOUUUUNC";

    /// <summary>
    /// Primer y segundo apellido desde los grupos. Con tres o más y el último con partícula, lo anterior es
    /// un primer apellido compuesto ("GOMEZ RESTREPO" + "DE LA CRUZ").
    /// </summary>
    private static (string First, string Second) SplitSurnames(IReadOnlyList<string> groups) => groups.Count switch
    {
        0 => (string.Empty, string.Empty),
        1 => (groups[0], string.Empty),
        > 2 when IsParticle(Words(groups[^1])[0]) => (string.Join(' ', groups.Take(groups.Count - 1)), groups[^1]),
        _ => (groups[0], string.Join(' ', groups.Skip(1))),
    };
}
