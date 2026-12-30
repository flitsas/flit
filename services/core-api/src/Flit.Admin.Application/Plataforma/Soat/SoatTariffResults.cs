using System.Text.Json;

namespace Flit.Admin.Application.Plataforma.Soat;

public sealed record SoatBandResponse(
    Guid Id,
    string Code,
    string Name,
    int MinCc,
    int? MaxCc,
    bool IsActive,
    long RowVersion,
    DateTimeOffset? UpdatedAt,
    bool HasTariffs);

public sealed record SoatBandListResponse(IReadOnlyList<SoatBandResponse> Items);

/// <summary>Los límites llegan sin interpretar: omitir <paramref name="MaxCc"/> no crea un tramo sin tope.</summary>
public sealed record CreateSoatBandRequest(string? Code, string? Name, JsonElement MinCc, JsonElement MaxCc);

public sealed record UpdateSoatBandRequest(
    string? Name,
    JsonElement MinCc,
    JsonElement MaxCc,
    bool? IsActive,
    long? RowVersion);

public sealed record SoatClassResponse(Guid Id, string Code, string Name, bool IsActive);

public sealed record SoatTariffItemResponse(
    Guid VehicleTariffClassId,
    Guid SoatDisplacementBandId,
    long AmountCop,
    long RowVersion,
    DateTimeOffset? UpdatedAt);

public sealed record SoatTariffYearResponse(
    int Year,
    IReadOnlyList<SoatClassResponse> Classes,
    IReadOnlyList<SoatBandResponse> Bands,
    IReadOnlyList<SoatTariffItemResponse> Items);

/// <summary><paramref name="AmountCop"/> llega sin interpretar para distinguir null (retirar) de omitido o decimal.</summary>
public sealed record SoatTariffChangeRequest(
    Guid VehicleTariffClassId,
    Guid SoatDisplacementBandId,
    JsonElement AmountCop,
    long? RowVersion);

public sealed record UpdateSoatTariffsRequest(IReadOnlyList<SoatTariffChangeRequest?>? Items);

public static class SoatTariffErrors
{
    public const string CodigoInvalido = "codigo_invalido";
    public const string NombreObligatorio = "nombre_obligatorio";
    public const string NombreInvalido = "nombre_invalido";
    public const string RangoInvalido = "rango_invalido";
    public const string EstadoObligatorio = "estado_obligatorio";
    public const string TramoDuplicado = "tramo_duplicado";
    public const string TramoTraslapado = "tramo_traslapado";
    public const string TramoConTarifas = "tramo_con_tarifas";
    public const string TramoNoEncontrado = "tramo_no_encontrado";
    public const string TramoInactivo = "tramo_inactivo";
    public const string ClaseNoEncontrada = "clase_no_encontrada";
    public const string ClaseInactiva = "clase_inactiva";
    public const string CeldaDuplicada = "celda_duplicada";
}
