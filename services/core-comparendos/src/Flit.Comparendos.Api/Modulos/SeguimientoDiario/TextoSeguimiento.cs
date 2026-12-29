using System.Globalization;
using System.Text.RegularExpressions;
using Flit.Comparendos.Api.Modulos.Plantillas;
using Flit.Comparendos.Domain.Tiempo;

namespace Flit.Comparendos.Api.Modulos.SeguimientoDiario;

/// <summary>Fechas, horas, listas y nombres del seguimiento, escritos a mano: el servicio no tiene la cultura es-CO.</summary>
internal static partial class TextoSeguimiento
{
    private static readonly string[] Dias = ["domingo", "lunes", "martes", "miércoles", "jueves", "viernes", "sábado"];
    private static readonly string[] Meses = ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];
    private static readonly string[] Numeros = ["cero", "uno", "dos", "tres", "cuatro", "cinco", "seis", "siete", "ocho", "nueve", "diez"];

    /// <summary>«lunes 28 de diciembre»; con el año si no es el de <paramref name="referencia"/>.</summary>
    public static string Dia(DateOnly d, DateOnly? referencia = null) =>
        $"{Dias[(int)d.DayOfWeek]} {d.Day} de {Meses[d.Month - 1]}" + (referencia is { } r && r.Year != d.Year ? $" de {d.Year}" : string.Empty);

    /// <summary>«8:00 a. m.», «2:30 p. m.».</summary>
    public static string Hora(TimeOnly h) =>
        $"{(h.Hour % 12 == 0 ? 12 : h.Hour % 12)}:{h.Minute.ToString("00", CultureInfo.InvariantCulture)} {(h.Hour < 12 ? "a. m." : "p. m.")}";

    /// <summary>«el viernes 25» (mismo mes que <paramref name="referencia"/>) o «el jueves 31 de diciembre».</summary>
    public static string ElDia(DateOnly d, DateOnly referencia) =>
        d.Year == referencia.Year && d.Month == referencia.Month ? $"el {Dias[(int)d.DayOfWeek]} {d.Day}" : $"el {Dia(d, referencia)}";

    /// <summary>«hoy a las 7:10 a. m.», «ayer a las 2:30 p. m.», «el viernes 25 a la 1:00 p. m.».</summary>
    public static string Cuando(DateTimeOffset instante, DateOnly hoy)
    {
        var dia = ColombiaTime.DayOf(instante);
        return $"{(dia == hoy ? "hoy" : dia == hoy.AddDays(-1) ? "ayer" : ElDia(dia, hoy))} {ALas(instante)}";
    }

    /// <summary>«de hoy a las 7:10 a. m.», «del domingo 27 a las 7:10 a. m.».</summary>
    public static string DeCuando(DateTimeOffset instante, DateOnly hoy) =>
        Cuando(instante, hoy) is var c && c.StartsWith("el ", StringComparison.Ordinal) ? $"del {c[3..]}" : $"de {c}";

    /// <summary>«a las 7:10 a. m.», «a la 1:00 p. m.».</summary>
    public static string ALas(DateTimeOffset instante)
    {
        var hora = HoraDe(instante);
        return $"{(hora.Hour % 12 == 1 ? "a la" : "a las")} {Hora(hora)}";
    }

    public static TimeOnly HoraDe(DateTimeOffset instante) => TimeOnly.FromDateTime(ColombiaTime.From(instante).DateTime);

    /// <summary>«a», «a y b», «a, b e Itagüí».</summary>
    public static string Unir(IReadOnlyList<string> partes) => partes.Count switch
    {
        0 => string.Empty,
        1 => partes[0],
        _ => $"{string.Join(", ", partes.Take(partes.Count - 1))} {(SuenaI(partes[^1]) ? "e" : "y")} {partes[^1]}",
    };

    private static bool SuenaI(string s) =>
        s.Length > 0 && ("iíIÍ".Contains(s[0], StringComparison.Ordinal)
            || (s.StartsWith("hi", StringComparison.OrdinalIgnoreCase) && !(s.Length > 2 && "aeAE".Contains(s[2], StringComparison.Ordinal))));

    public static string EnLetras(int n) => n >= 0 && n < Numeros.Length ? Numeros[n] : Miles(n);

    /// <summary>«6.141», como en las tarjetas.</summary>
    public static string Miles(int n) => n.ToString("N0", CultureInfo.InvariantCulture).Replace(',', '.');

    /// <summary>«$633.111», pegado, para que no se parta en el chat.</summary>
    public static string? Pesos(decimal? v) => Formato.Pesos(v)?.Replace("$ ", "$", StringComparison.Ordinal);

    /// <summary>Cierra la frase. Si ya termina en punto («a. m.») no pone otro.</summary>
    public static string Punto(string s) => s.EndsWith('.') ? s : s + ".";

    public static string Mayuscula(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>El nombre corto de la empresa: sin la sigla legal y en mayúsculas y minúsculas («MOBILIZE LEASE&amp;CO S.A.S.» → «Mobilize Lease&amp;Co»).</summary>
    public static string Empresa(string? nombre)
    {
        var limpio = SiglaLegal().Replace(nombre?.Trim() ?? string.Empty, string.Empty).TrimEnd(' ', ',', '.');
        var propio = Formato.NombrePropio(limpio.Length > 0 ? limpio : nombre) ?? string.Empty;
        return LetraTrasSigno().Replace(propio, m => m.Value.ToUpperInvariant());
    }

    [GeneratedRegex(@"[\s,]+(S\.?\s?A\.?\s?S\.?|S\.?\s?A\.?|LTDA\.?|LIMITADA|E\.?\s?S\.?\s?P\.?)(\s+(BIC|E\.?\s?S\.?\s?P\.?))?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SiglaLegal();

    [GeneratedRegex(@"&\p{Ll}", RegexOptions.CultureInvariant)]
    private static partial Regex LetraTrasSigno();
}
