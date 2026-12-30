using System.Text.Json;

namespace Flit.Admin.Application.Plataforma.FlitService;

public sealed record FlitServiceTariffItemResponse(
    Guid ProcedureTypeId,
    string Code,
    string Name,
    string Family,
    bool IsActive,
    long? AmountCop,
    long? RowVersion,
    DateTimeOffset? UpdatedAt);

public sealed record FlitServiceTariffYearResponse(
    Guid TenantId,
    string CompanyName,
    int Year,
    IReadOnlyList<FlitServiceTariffItemResponse> Items);

/// <summary><paramref name="AmountCop"/> llega sin interpretar para distinguir null (retirar) de omitido o decimal.</summary>
public sealed record FlitServiceTariffChangeRequest(Guid ProcedureTypeId, JsonElement AmountCop, long? RowVersion);

public sealed record UpdateFlitServiceTariffsRequest(IReadOnlyList<FlitServiceTariffChangeRequest?>? Items);

public static class FlitServiceTariffErrors
{
    public const string CompaniaNoEncontrada = "compania_no_encontrada";
    public const string CompaniaNoAplica = "compania_no_aplica";
    public const string TipoNoEncontrado = "tipo_no_encontrado";
    public const string TipoInactivo = "tipo_inactivo";
    public const string TipoDuplicado = "tipo_duplicado";
}
