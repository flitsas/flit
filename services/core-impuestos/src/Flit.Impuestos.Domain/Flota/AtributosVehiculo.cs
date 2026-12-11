using System.Globalization;
using Flit.Impuestos.Domain.Liquidaciones;

namespace Flit.Impuestos.Domain.Flota;

/// <summary>
/// Normalización de los atributos no personales del vehículo que se proyectan en la flota (HU #14959 E4, enmienda 1 de ADR-0098):
/// energía (desde <c>vehicle.fuelType</c> del portal o <c>tipo_combustible</c> del RUNT), servicio, año del modelo, fecha de
/// matrícula y rango de antigüedad. Un dato ausente es null, nunca un valor por defecto.
/// </summary>
/// <example>
/// <code>
/// AtributosVehiculo.Energia("Híbrido gasolina eléctrico"); // "HIBRIDO"
/// AtributosVehiculo.RangoAntiguedad(2019, 2026);          // "6-10"
/// </code>
/// </example>
public static class AtributosVehiculo
{
    public const string Combustion = "COMBUSTION";
    public const string Hibrido = "HIBRIDO";
    public const string Electrico = "ELECTRICO";
    public const string Otro = "OTRO";

    private static readonly string[] DeCombustion = ["GASOL", "DIESEL", "ACPM", "GAS", "ETANOL", "BIOCOMB", "COMBUST", "GLP", "GNV"];
    private static readonly string[] FormatosFecha = ["dd/MM/yyyy", "yyyy-MM-dd", "d/M/yyyy", "yyyy/MM/dd", "dd-MM-yyyy"];

    /// <summary>COMBUSTION, HIBRIDO, ELECTRICO u OTRO; null si no hay dato.</summary>
    public static string? Energia(string? combustible)
    {
        var t = ServicioVehiculo.Normalizar(combustible);
        if (t.Length == 0)
            return null;
        if (t.Contains("HIBRID", StringComparison.Ordinal))
            return Hibrido;
        if (t.Contains("ELECTRIC", StringComparison.Ordinal))
            return Electrico;
        return DeCombustion.Any(c => t.Contains(c, StringComparison.Ordinal)) ? Combustion : Otro;
    }

    /// <summary>PARTICULAR, PUBLICO, OFICIAL u OTRO; null si no hay dato.</summary>
    public static string? Servicio(string? tipoServicio)
    {
        var t = ServicioVehiculo.Normalizar(tipoServicio);
        if (t.Length == 0)
            return null;
        if (t.Contains("PARTICULAR", StringComparison.Ordinal))
            return "PARTICULAR";
        if (t.Contains("PUBLICO", StringComparison.Ordinal))
            return "PUBLICO";
        return t.Contains("OFICIAL", StringComparison.Ordinal) ? "OFICIAL" : "OTRO";
    }

    /// <summary>Año del modelo entre 1900 y 2100; null si el texto no es un año.</summary>
    public static int? AnioModelo(string? modelo) =>
        int.TryParse(modelo?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var anio) && anio is >= 1900 and <= 2100 ? anio : null;

    public static DateOnly? Fecha(string? texto) =>
        DateOnly.TryParseExact(texto?.Trim(), FormatosFecha, CultureInfo.InvariantCulture, DateTimeStyles.None, out var f) ? f : null;

    /// <summary>Rango de antigüedad del filtro gerencial: 0-5, 6-10, 11-20 o 21+ años según el modelo.</summary>
    public static string? RangoAntiguedad(int? modeloAnio, int anioActual)
    {
        if (modeloAnio is not { } m)
            return null;
        var anios = Math.Max(0, anioActual - m);
        return anios switch
        {
            <= 5 => "0-5",
            <= 10 => "6-10",
            <= 20 => "11-20",
            _ => "21+",
        };
    }

    /// <summary>El año de modelo mínimo (inclusive) y máximo (inclusive) de un rango de antigüedad; null si el rango no es válido.</summary>
    public static (int Desde, int Hasta)? AniosDeRango(string? rango, int anioActual) => rango switch
    {
        "0-5" => (anioActual - 5, 2100),
        "6-10" => (anioActual - 10, anioActual - 6),
        "11-20" => (anioActual - 20, anioActual - 11),
        "21+" => (1900, anioActual - 21),
        _ => null,
    };
}
