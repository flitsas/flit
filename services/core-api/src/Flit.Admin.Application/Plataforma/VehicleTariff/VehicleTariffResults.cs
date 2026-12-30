using Flit.Admin.Domain.Plataforma.VehicleTariff;

namespace Flit.Admin.Application.Plataforma.VehicleTariff;

public sealed record VehicleTariffClassResponse(Guid Id, string Code, string Name, bool IsActive);

public sealed record RuntVehicleClassMapResponse(
    Guid Id,
    string RuntClassNormalized,
    Guid VehicleTariffClassId,
    string VehicleTariffClassCode,
    bool IsActive);

public sealed record TransitOfficeVehicleClassMapResponse(
    Guid Id,
    Guid TransitOfficeId,
    string OtClassNormalized,
    Guid VehicleTariffClassId,
    string VehicleTariffClassCode,
    bool IsActive);

public sealed record CreateVehicleTariffClassRequest(string? Code, string? Name, bool? IsActive = null);

public sealed record UpdateVehicleTariffClassRequest(string? Name, bool? IsActive);

/// <summary>
/// Sin <c>VehicleTariffClassId</c> cambia solo <c>IsActive</c> (obligatorio en ese caso) y conserva la
/// clase guardada; con ella, crea o actualiza el mapeo.
/// </summary>
public sealed record RuntVehicleClassMapRequest(string? RuntClass, Guid? VehicleTariffClassId, bool? IsActive);

/// <summary>Misma regla que <see cref="RuntVehicleClassMapRequest"/>.</summary>
public sealed record TransitOfficeVehicleClassMapRequest(string? OtClass, Guid? VehicleTariffClassId, bool? IsActive);

public static class VehicleTariffErrors
{
    public const string CodigoObligatorio = "codigo_obligatorio";
    public const string NombreObligatorio = "nombre_obligatorio";
    public const string NombreInvalido = "nombre_invalido";
    public const string CodigoInvalido = "codigo_invalido";
    public const string CodigoDuplicado = "codigo_duplicado";
    public const string MapaDuplicado = "mapa_duplicado";
    public const string ClaseNoEncontrada = "clase_no_encontrada";
    public const string MapaVacio = "mapa_vacio";
    public const string LimiteMapeos = "limite_mapeos";
    public const string ClaseRuntObligatoria = "clase_runt_obligatoria";
    public const string ClaseRuntInvalida = "clase_runt_invalida";
    public const string ClaseOtObligatoria = "clase_ot_obligatoria";
    public const string ClaseOtInvalida = "clase_ot_invalida";
    public const string ClaseTarifarioObligatoria = "clase_tarifario_obligatoria";
    public const string OrganismoNoEncontrado = "organismo_no_encontrado";
    public const string ClaseInactiva = "clase_inactiva";
    public const string MapaNoEncontrado = "mapa_no_encontrado";
    public const string EstadoObligatorio = "estado_obligatorio";
}

internal static class VehicleTariffMapper
{
    public static VehicleTariffClassResponse ToResponse(VehicleTariffClassItem item) =>
        new(item.Id, item.Code, item.Name, item.IsActive);

    public static RuntVehicleClassMapResponse ToResponse(RuntVehicleClassMapItem item) =>
        new(item.Id, item.RuntClassNormalized, item.VehicleTariffClassId, item.VehicleTariffClassCode, item.IsActive);

    public static TransitOfficeVehicleClassMapResponse ToResponse(TransitOfficeVehicleClassMapItem item) =>
        new(item.Id, item.TransitOfficeId, item.OtClassNormalized, item.VehicleTariffClassId, item.VehicleTariffClassCode, item.IsActive);
}
