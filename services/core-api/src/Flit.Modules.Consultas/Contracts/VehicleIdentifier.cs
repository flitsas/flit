namespace Flit.Tramites.Application.UseCases.Consultations;

/// <summary>
/// Clasifica el valor del campo <c>vin</c> de una consulta de vehículo. En Matrícula Inicial el mismo
/// campo admite el VIN (17 alfanuméricos) o, para maquinaria y vehículos sin VIN (p. ej. un montacargas
/// serie <c>A5AD01144</c>), el número de serie (6 a 16 alfanuméricos). Nunca bloquea: lo que no encaja
/// en ninguno queda como <see cref="Kind.None"/> y cada proveedor decide cómo responder.
/// </summary>
public static class VehicleIdentifier
{
    public enum Kind { None, Vin, Serie }

    public const int VinLength = 17;
    public const int SerieMinLength = 6;
    public const int SerieMaxLength = 16;

    /// <summary>17 alfanuméricos = VIN (igual que hasta ahora); 6 a 16 alfanuméricos ASCII = serie.</summary>
    public static Kind Classify(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return Kind.None;

        var v = value.Trim();
        foreach (var c in v)
        {
            if (!char.IsAsciiLetterOrDigit(c))
                return Kind.None;
        }

        if (v.Length == VinLength)
            return Kind.Vin;

        return v.Length is >= SerieMinLength and <= SerieMaxLength ? Kind.Serie : Kind.None;
    }

    public static bool IsVin(string? value) => Classify(value) == Kind.Vin;

    public static bool IsSerie(string? value) => Classify(value) == Kind.Serie;

    /// <summary>Forma que se envía al proveedor para una serie: sin espacios y en mayúsculas.</summary>
    public static string NormalizeSerie(string value) => value.Trim().ToUpperInvariant();
}

/// <summary>
/// Un proveedor que implementa esto declara de antemano si puede atender el contexto. La cadena
/// (<see cref="ConsultationProviderChainResolver"/>) se salta a los que dicen que no, sin gastar la
/// llamada (p. ej. Kyverum RUNT rechaza siempre una serie: exige 11-17 caracteres sin I/O/Q).
/// </summary>
public interface IConsultationInputSupport
{
    bool Supports(ConsultationContext ctx);
}
