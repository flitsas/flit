using Flit.Admin.Domain.Plataforma.OtTariff;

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
    string Origin,
    bool IsQuotable,
    bool FlitTypeRecognized,
    DateTimeOffset? UpdatedAt,
    long RowVersion);

public sealed record OtTariffYearRowsResponse(
    Guid TransitOfficeId,
    string TransitOfficeName,
    string? TransitOfficeCode,
    short Year,
    bool ChargesTaxOrSemaforizacion,
    IReadOnlyList<OtTariffRowResponse> Items);

public sealed record PatchOtTariffRowTotalRequest(long? TotalCop, long? RowVersion);

/// <summary>
/// Cuerpo de alta y edición. Solo lleva lo que la persona escribe: SUMA, CONTROL, tipo resuelto, origen y
/// autoría los pone el servidor (SP-14). <c>RowVersion</c> solo se usa al editar.
/// </summary>
public sealed record OtTariffRowRequest(
    string? TemplateProcedureCode,
    string? ProcedureName,
    string? Variant,
    Guid? VehicleTariffClassId,
    string? DocumentName,
    string? FlitTypeRaw,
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
    string? SourcePage,
    string? Observation,
    long? RowVersion);

/// <summary>Valores que ofrecen los selectores del formulario de fila.</summary>
public sealed record OtTariffOptionsResponse(
    IReadOnlyList<OtTariffCodeOption> ProcedureCodes,
    IReadOnlyList<OtTariffOption> VehicleClasses,
    IReadOnlyList<OtTariffCodeOption> FlitTypes);

public sealed record OtTariffCodeOption(string Code, string Name);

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
    public const string GranoDuplicado = "grano_duplicado";
    public const string TipoFlitDuplicado = "tipo_flit_duplicado";
    public const string CodigoTramiteObligatorio = "codigo_tramite_obligatorio";
    public const string CodigoTramiteDesconocido = "codigo_tramite_desconocido";
    public const string ClaseObligatoria = "clase_obligatoria";
    public const string ClaseDesconocida = "clase_desconocida";
    public const string TipoFlitObligatorio = "tipo_flit_obligatorio";
    public const string TipoFlitInvalido = "tipo_flit_invalido";
    public const string TextoDemasiadoLargo = "texto_demasiado_largo";
    public const string ConceptoInvalido = "concepto_invalido";
    public const string LimiteFilas = "limite_filas";
}
