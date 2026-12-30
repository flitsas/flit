namespace Flit.Admin.Application.Plataforma.OtTariff;

public sealed record OtAdditionalChargeResponse(
    Guid Id,
    Guid TransitOfficeId,
    short Year,
    string Concept,
    string Applies,
    string ProceduresText,
    Guid? VehicleTariffClassId,
    string VehicleClassCode,
    string ValueType,
    long? AmountCop,
    decimal? Rate,
    string? Observation,
    bool IsNotice,
    string Origin,
    DateTimeOffset? UpdatedAt,
    long RowVersion);

public sealed record OtAdditionalChargeListResponse(
    Guid TransitOfficeId,
    string TransitOfficeName,
    string? TransitOfficeCode,
    short Year,
    IReadOnlyList<OtAdditionalChargeResponse> Items);

/// <summary>
/// Cuerpo de alta y edición. Solo lleva lo que la persona escribe: origen, lote, vigencia y autoría los
/// pone el servidor (SP-14). <c>RowVersion</c> solo se usa al editar.
/// </summary>
public sealed record OtAdditionalChargeRequest(
    string? Concept,
    string? Applies,
    string? ProceduresText,
    Guid? VehicleTariffClassId,
    string? ValueType,
    long? AmountCop,
    decimal? Rate,
    string? Observation,
    long? RowVersion);

public static class OtAdditionalChargeErrors
{
    public const string AnioInvalido = "anio_invalido";
    public const string AnioNoEncontrado = "anio_no_encontrado";
    public const string OrganismoNoEncontrado = "organismo_no_encontrado";
    public const string CobroNoEncontrado = "cobro_no_encontrado";
    public const string CobroDuplicado = "cobro_duplicado";
    public const string ConflictoConcurrencia = "conflicto_concurrencia";
    public const string ConceptoObligatorio = "concepto_obligatorio";
    public const string ConceptoReservado = "concepto_reservado";
    public const string AplicaInvalido = "aplica_invalido";
    public const string TipoValorInvalido = "tipo_valor_invalido";
    public const string ValorInvalido = "valor_invalido";
    public const string ClaseDesconocida = "clase_desconocida";
    public const string TextoDemasiadoLargo = "texto_demasiado_largo";
    public const string RowVersionObligatorio = "row_version_obligatorio";
    public const string LimiteCobros = "limite_cobros";
}
