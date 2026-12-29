namespace Flit.Admin.Application.Plataforma.OtTariff;

public sealed record OtTariffImportResponse(
    Guid Id,
    Guid ImportId,
    Guid TransitOfficeId,
    short Year,
    string SourceFilename,
    string SourceTitle,
    string SourceOfficeCode,
    string Status,
    int RowCount,
    int InsertedCount,
    int UpdatedCount,
    int RetiredCount,
    int SinTipoActivoCount,
    int VarianteCount,
    int ControlNoOkCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ConfirmedAt);

public sealed record OtTariffImportListResponse(IReadOnlyList<OtTariffImportResponse> Items);

public static class OtTariffImportErrors
{
    public const string AnioInvalido = "anio_invalido";
    public const string AnioNoEncontrado = "anio_no_encontrado";
    public const string AnioNoCoincide = "anio_no_coincide";
    public const string OrganismoNoEncontrado = "organismo_no_encontrado";
    public const string ImportacionNoEncontrada = "importacion_no_encontrada";
    public const string ArchivoRequerido = "archivo_requerido";
    public const string ArchivoInvalido = "archivo_invalido";
    public const string CodigoOtNoCoincide = "codigo_ot_no_coincide";
    public const string ImportacionNoPendiente = "importacion_no_pendiente";
    public const string GranoDuplicado = "grano_duplicado";
    public const string ClaseDesconocida = "clase_desconocida";
    public const string CodigoTramiteDesconocido = "codigo_tramite_desconocido";
    public const string CeldaInvalida = "celda_invalida";
    public const string LimiteFilas = "limite_filas";
    public const string ArchivoSinFilas = "archivo_sin_filas";
    public const string ConflictoConcurrencia = "conflicto_concurrencia";
}
