using System.Globalization;

namespace Flit.Comparendos.Api.Infraestructura.Pdf.InformeGerencial;

/// <summary>
/// Formatos del informe, los mismos de la pantalla de Reportes (<c>frontend-comparendos/lib/reportes.ts</c>, <c>pesosCorto</c> y
/// <c>numeroCorto</c>): «$ 3,9 mil M», «$ 126,2 M», «$ 880.000»; miles con punto y porcentajes «62 %».
/// </summary>
internal static class InformeFormato
{
    private static readonly string[] Meses = ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];

    public static string Miles(decimal n) => Math.Round(n, 0, MidpointRounding.AwayFromZero).ToString("#,0", CultureInfo.InvariantCulture).Replace(',', '.');

    public static string Miles(int n) => Miles((decimal)n);

    /// <summary>Pesos abreviados como en la pantalla: por debajo de un millón, completos.</summary>
    public static string Pesos(decimal? valor)
    {
        if (valor is not { } v)
            return "—";
        return Math.Abs(v) < 1_000_000m ? $"$ {Miles(v)}" : $"$ {NumeroCorto(v)}";
    }

    /// <summary>1.500.000 → «1,5 M»; 12.000 → «12 mil». Sube de escala cuando el redondeo llega a 1.000 (999.950.000 → «1 mil M»).</summary>
    public static string NumeroCorto(decimal n)
    {
        static decimal R(decimal x) => Math.Round(x * 10, 0, MidpointRounding.AwayFromZero) / 10;
        static string F(decimal x) => x.ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',');
        var a = Math.Abs(n);
        if (a >= 1e9m || R(a / 1e6m) >= 1000)
            return $"{F(R(n / 1e9m))} mil M";
        if (a >= 1e6m || R(a / 1e3m) >= 1000)
            return $"{F(R(n / 1e6m))} M";
        if (a >= 1e3m || R(a) >= 1000)
            return $"{F(R(n / 1e3m))} mil";
        return F(R(n));
    }

    /// <summary>Una tasa en 0–1 (contrato: <c>TasaExitoDp</c>, <c>ParteCartera.Porcentaje</c>, <c>TasaExito</c>) como «62 %».</summary>
    public static string Tasa(decimal? tasa) => tasa is { } t ? Porcentaje(t * 100) : "—";

    /// <summary>Un porcentaje ya en 0–100 como «23 %» (sin decimales desde 10; con uno por debajo: «2,3 %»).</summary>
    public static string Porcentaje(decimal p, bool conSigno = false)
    {
        var texto = Math.Abs(p) >= 10 || p == Math.Round(p) ? Miles(p) : Math.Round(p, 1, MidpointRounding.AwayFromZero).ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',');
        return (conSigno && p > 0 ? "+" : "") + texto + " %";
    }

    public static string Plural(int n, string uno, string varios) => $"{Miles(n)} {(n == 1 ? uno : varios)}";

    public static string Fecha(DateOnly d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    public static string FechaLarga(DateOnly d) => $"{d.Day} de {Meses[d.Month - 1]} de {d.Year}";

    /// <summary>«1 al 30 de noviembre de 2026», «15 de octubre al 14 de noviembre de 2026» o con los dos años.</summary>
    public static string Periodo(DateOnly desde, DateOnly hasta)
    {
        if (desde == hasta)
            return FechaLarga(desde);
        if (desde.Year != hasta.Year)
            return $"{FechaLarga(desde)} al {FechaLarga(hasta)}";
        if (desde.Month != hasta.Month)
            return $"{desde.Day} de {Meses[desde.Month - 1]} al {FechaLarga(hasta)}";
        return $"{desde.Day} al {FechaLarga(hasta)}";
    }

    /// <summary>«2026-11» → «Nov 26» (eje de las gráficas) o «noviembre de 2026» (frases). Si no es «aaaa-mm», se deja como viene.</summary>
    public static string MesCorto(string periodo) =>
        Mes(periodo) is { } m ? $"{char.ToUpperInvariant(Meses[m.Mes - 1][0])}{Meses[m.Mes - 1][1..3]} {m.Anio % 100:00}" : periodo;

    public static string MesLargo(string periodo) => Mes(periodo) is { } m ? $"{Meses[m.Mes - 1]} de {m.Anio}" : periodo;

    private static (int Anio, int Mes)? Mes(string periodo) =>
        periodo.Length >= 7 && int.TryParse(periodo.AsSpan(0, 4), CultureInfo.InvariantCulture, out var a) && int.TryParse(periodo.AsSpan(5, 2), CultureInfo.InvariantCulture, out var m) && m is >= 1 and <= 12
            ? (a, m)
            : null;
}
