using System.Text.Json;
using Flit.Admin.Application.Plataforma.CompanyTariff;
using Flit.Admin.Domain.Plataforma.MontosAnuales;

namespace Flit.Admin.Application.Plataforma.MontosAnuales;

public enum MontosAnualesFallo
{
    NoEncontrado,
    Conflicto,
    Invalido,
}

/// <summary>Rechazo de una operación. <paramref name="ItemIndex"/> es la posición (base 0) del elemento que lo causó.</summary>
public sealed record MontosAnualesError(string Error, MontosAnualesFallo Tipo, int? ItemIndex = null)
{
    public static MontosAnualesError Invalido(string error, int? itemIndex = null) =>
        new(error, MontosAnualesFallo.Invalido, itemIndex);

    public static MontosAnualesError NoEncontrado(string error) => new(error, MontosAnualesFallo.NoEncontrado);

    public static MontosAnualesError Conflicto(int? itemIndex = null) =>
        new(MontosAnualesErrors.ConflictoConcurrencia, MontosAnualesFallo.Conflicto, itemIndex);
}

public static class MontosAnualesErrors
{
    public const string AnioInvalido = CompanyTariffYearErrors.AnioInvalido;
    public const string AnioNoEncontrado = CompanyTariffYearErrors.AnioNoEncontrado;
    public const string ConflictoConcurrencia = CompanyTariffYearErrors.ConflictoConcurrencia;
    public const string SinCambios = "sin_cambios";
    public const string LimiteElementos = "limite_elementos";
    public const string MontoInvalido = "monto_invalido";
}

/// <summary>Reglas comunes de los lotes de montos por año (HU #15297 y #15298).</summary>
internal static class MontosAnualesReglas
{
    public const long MaximoCop = 999_999_999_999;

    public static bool AnioValido(int year) =>
        year is >= CompanyTariffCalendar.MinYear and <= CompanyTariffCalendar.MaxYear;

    /// <summary>Se revisa antes de tocar la base.</summary>
    public static MontosAnualesError? Tamano(int count, int max)
    {
        if (count == 0)
            return MontosAnualesError.Invalido(MontosAnualesErrors.SinCambios);
        return count > max ? MontosAnualesError.Invalido(MontosAnualesErrors.LimiteElementos) : null;
    }

    /// <summary>
    /// Entero o null explícito. Un campo omitido no es null: retirar un monto exige pedirlo, y un decimal o un
    /// texto no se redondea ni se convierte.
    /// </summary>
    public static bool TryEnteroONull(JsonElement json, long min, long max, out long? valor)
    {
        valor = null;
        if (json.ValueKind == JsonValueKind.Null)
            return true;
        if (json.ValueKind != JsonValueKind.Number || !json.TryGetInt64(out var entero) || entero < min || entero > max)
            return false;
        valor = entero;
        return true;
    }
}
