namespace Flit.Admin.Application.Plataforma.OtTariff;

public sealed record OtTariffRowResponse(
    Guid Id,
    Guid TransitOfficeId,
    short Year,
    string TemplateProcedureCode,
    string? ProcedureName,
    string Variant,
    Guid VehicleTariffClassId,
    string VehicleClassCode,
    string? DocumentName,
    string FlitTypeRaw,
    Guid? ProcedureTypeId,
    long? OrganismRightsCop,
    long? MinistryRightsCop,
    long? RuntRightsCop,
    long? CuplCop,
    long? LicenseOrPlateCop,
    long? PlateSpeciesCop,
    long? PlateIssueCop,
    long? ProvisionalPermitCop,
    long? TaxiStickersCop,
    long? OperationCardCop,
    long? TotalCop,
    long? ConceptsSumCop,
    string ControlStatus,
    string? SourcePage,
    string? Observation,
    long RowVersion);

public sealed record OtTariffYearRowsResponse(
    Guid TransitOfficeId,
    short Year,
    bool ChargesTaxOrSemaforizacion,
    IReadOnlyList<OtTariffRowResponse> Items);

public sealed record PatchOtTariffRowTotalRequest(long? TotalCop, long? RowVersion);

public static class OtTariffRowErrors
{
    public const string AnioInvalido = "anio_invalido";
    public const string AnioNoEncontrado = "anio_no_encontrado";
    public const string OrganismoNoEncontrado = "organismo_no_encontrado";
    public const string FilaNoEncontrada = "fila_no_encontrada";
    public const string TotalObligatorio = "total_obligatorio";
    public const string TotalInvalido = "total_invalido";
    public const string RowVersionObligatorio = "row_version_obligatorio";
    public const string ConflictoConcurrencia = "conflicto_concurrencia";
}
