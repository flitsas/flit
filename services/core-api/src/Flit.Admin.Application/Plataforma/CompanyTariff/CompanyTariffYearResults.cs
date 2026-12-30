namespace Flit.Admin.Application.Plataforma.CompanyTariff;

public sealed record CompanyTariffYearResponse(Guid Id, short Year, DateTimeOffset CreatedAt);

public sealed record CompanyTariffYearListResponse(
    string TimeZone,
    int CurrentYear,
    IReadOnlyList<CompanyTariffYearResponse> Items);

public sealed record CreateCompanyTariffYearRequest(int? Year);

public sealed record TransitOfficeYearSettingsResponse(
    Guid Id,
    Guid TransitOfficeId,
    short Year,
    bool ChargesTaxOrSemaforizacion);

public sealed record UpdateTransitOfficeYearSettingsRequest(bool? ChargesTaxOrSemaforizacion);

public static class CompanyTariffYearErrors
{
    public const string AnioObligatorio = "anio_obligatorio";
    public const string AnioInvalido = "anio_invalido";
    public const string AnioDuplicado = "anio_duplicado";
    public const string AnioNoEncontrado = "anio_no_encontrado";
    public const string OrganismoNoEncontrado = "organismo_no_encontrado";
    public const string FlagObligatorio = "flag_obligatorio";
    public const string ConflictoConcurrencia = "conflicto_concurrencia";
}

public static class CompanyTariffCalendar
{
    public const string TimeZoneId = "America/Bogota";
    public const short MinYear = 2020;
    public const short MaxYear = 2100;
}
