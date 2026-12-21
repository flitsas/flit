using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Tramites.Services;

namespace Flit.Tramites.Domain.Tramites.ValueObjects;

/// <summary>
/// Llave con la que una familia admite UN solo trámite en proceso por vehículo (CF-01, HU #10876): VIN en
/// matrícula inicial, placa en traspaso. Las demás familias no tienen llave.
/// </summary>
public sealed record VehiculoLlave
{
    /// <summary>Largo de las columnas <c>vin</c> y <c>plate</c> de <c>tramites.procedure_instances</c>.</summary>
    public const int LargoMaximo = 20;

    private VehiculoLlave(ProcedureFamily familia, string valor)
    {
        Familia = familia;
        Valor = valor;
    }

    public ProcedureFamily Familia { get; }

    /// <summary>VIN o placa ya normalizados.</summary>
    public string Valor { get; }

    /// <summary><c>field_key</c> que lleva la llave de la familia, o <c>null</c> si la familia no tiene.</summary>
    public static string? CampoDe(ProcedureFamily? familia) => familia switch
    {
        ProcedureFamily.Matriculas => "vin",
        ProcedureFamily.Traspaso => "plate",
        _ => null,
    };

    /// <summary>Llave del vehículo, o <c>null</c> si la familia no tiene o el dato viene vacío.</summary>
    public static VehiculoLlave? Para(ProcedureFamily? familia, string? vin, string? plate)
    {
        var valor = familia switch
        {
            ProcedureFamily.Matriculas => VinNormalizer.Normalize(vin),
            ProcedureFamily.Traspaso => NormalizarPlaca(plate),
            _ => null,
        };
        return valor is null ? null : new VehiculoLlave(familia!.Value, valor);
    }

    public static string? NormalizarPlaca(string? plate) =>
        string.IsNullOrWhiteSpace(plate) ? null : plate.Trim().ToUpperInvariant();
}
