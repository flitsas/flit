using System.Text.RegularExpressions;
using Flit.Comparendos.Domain.Plantillas;

namespace Flit.Comparendos.Domain.Dp.Cartas;

/// <summary>
/// DP 2.0 (S2.5): lo que se puede guardar en un borrador del texto legal y lo que le falta para aprobarlo. Un borrador se guarda a medias; el
/// aprobado sale en todas las cartas, así que no puede tener partes vacías ni datos que no existen.
/// </summary>
public static partial class ValidadorTextoDp
{
    public const int LargoLinea = 300, LargoParrafo = 5_000, LargoBloque = 12_000, MaximoParrafos = 20;

    /// <returns>El contenido como se guarda, sin caracteres invisibles ni espacios de más, o por qué no se puede guardar.</returns>
    public static (ContenidoTextoDp? Contenido, string? Problema) Ordenar(ContenidoTextoDp? c)
    {
        if (c?.Argumentos is null || c.Bloques is null || c.Argumentos.Any(a => a is null))
            return (null, "El texto llegó incompleto. Actualiza la página y vuelve a intentarlo.");
        if (!c.Argumentos.Select(a => a.Letra).Order().SequenceEqual(Enum.GetValues<LetraArgumento>()))
            return (null, "Deben venir los diez argumentos, de la A a la J, una sola vez.");
        if (c.Bloques.Count != CatalogoTextoDp.Bloques.Count || CatalogoTextoDp.Bloques.Any(b => !c.Bloques.ContainsKey(b.Clave)))
            return (null, "Las partes del texto cambiaron. Actualiza la página y vuelve a intentarlo.");

        var limpio = new ContenidoTextoDp(
            [.. c.Argumentos.OrderBy(a => a.Letra).Select(a => new TextoArgumento(a.Letra, a.Activo, Linea(a.Corto), Linea(a.Titulo), Linea(a.Norma), Parrafos(a.Fundamento), Linea(a.Peticion), Parrafos(a.Pruebas)))],
            CatalogoTextoDp.Bloques.ToDictionary(b => b.Clave, b => b.PorRenglon ? string.Join('\n', Parrafos([c.Bloques[b.Clave]])) : Linea(c.Bloques[b.Clave]), StringComparer.Ordinal));
        return Largo(limpio) is { } parte ? (null, $"{parte} es demasiado largo.") : (limpio, null);
    }

    /// <summary>Lo que hay que corregir antes de aprobar. Vacío = se puede. Un argumento apagado no se revisa: no sale en ninguna carta.</summary>
    public static IReadOnlyList<string> Faltantes(ContenidoTextoDp c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var faltan = new List<string>();
        void Datos(string parte, IReadOnlyList<string> admite, params string[] textos)
        {
            foreach (var x in MotorPlantillas.Validar(admite.Contains, textos).Desconocidas)
                faltan.Add(x == MotorPlantillas.DosSino ? $"{parte} tiene dos «{{{{#sino}}}}» en la misma condición, y solo puede llevar uno"
                    : x.EndsWith(')') ? $"{parte} tiene una condición mal escrita o sin cerrar ({x.Split(' ')[0]})" : $"{parte} usa «{x}», que no se puede insertar ahí");
            // Una llave de menos no es una variable para el motor: saldría escrita tal cual en la carta.
            if (textos.Any(t => Etiqueta().Replace(t, string.Empty) is var resto && (resto.Contains("{{", StringComparison.Ordinal) || resto.Contains("}}", StringComparison.Ordinal))))
                faltan.Add($"{parte} tiene llaves sin cerrar");
        }

        if (!c.Argumentos.Any(a => a.Activo))
            faltan.Add("deja encendido al menos un argumento");
        foreach (var a in c.Argumentos.Where(a => a.Activo))
        {
            foreach (var (nombre, vacio) in new[] { ("el nombre corto", a.Corto.Length == 0), ("el título", a.Titulo.Length == 0), ("la norma", a.Norma.Length == 0), ("el fundamento", a.Fundamento.Count == 0), ("la petición", a.Peticion.Length == 0) })
            {
                if (vacio)
                    faltan.Add($"al argumento {a.Letra} le falta {nombre}");
            }

            Datos($"el encabezado del argumento {a.Letra}", [], a.Corto, a.Titulo, a.Norma);
            Datos($"el argumento {a.Letra}", CatalogoTextoDp.VariablesArgumento, [.. a.Fundamento, a.Peticion, .. a.Pruebas]);
        }

        foreach (var b in CatalogoTextoDp.Bloques)
        {
            var texto = c.Bloques.GetValueOrDefault(b.Clave) ?? string.Empty;
            if (texto.Length == 0 && !b.Opcional)
                faltan.Add($"{b.EnFrase} está vacío");
            Datos(b.EnFrase, b.Variables, texto);
        }

        return faltan;
    }

    private static string? Largo(ContenidoTextoDp c)
    {
        foreach (var a in c.Argumentos)
        {
            if (new[] { a.Corto, a.Titulo, a.Norma }.Any(x => x.Length > LargoLinea))
                return $"El encabezado del argumento {a.Letra}";
            if (a.Fundamento.Append(a.Peticion).Concat(a.Pruebas).Any(x => x.Length > LargoParrafo) || a.Fundamento.Count > MaximoParrafos || a.Pruebas.Count > MaximoParrafos)
                return $"El texto del argumento {a.Letra}";
        }

        return CatalogoTextoDp.Bloques.FirstOrDefault(b => c.Bloques[b.Clave].Length > (b.PorRenglon ? LargoBloque : LargoParrafo))?.EnFrase;
    }

    private static string Linea(string? texto) => Espacios().Replace(texto ?? string.Empty, " ").Trim();

    /// <summary>Un renglón pegado con un salto de línea es otro párrafo.</summary>
    private static IReadOnlyList<string> Parrafos(IReadOnlyList<string>? textos) =>
        [.. (textos ?? []).SelectMany(t => Saltos().Split(t ?? string.Empty)).Select(Linea).Where(t => t.Length > 0)];

    [GeneratedRegex(@"[\s\p{Cc}\p{Cf}]+", RegexOptions.CultureInvariant)]
    private static partial Regex Espacios();

    [GeneratedRegex(@"\{\{[^{}]*\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex Etiqueta();

    [GeneratedRegex(@"\r\n|[\r\n\u2028\u2029]", RegexOptions.CultureInvariant)]
    private static partial Regex Saltos();
}
