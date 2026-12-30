namespace Flit.Tramites.Application.UseCases.Cotizacion;

/// <summary>Claves con que los proveedores reciben y devuelven los datos del vehículo.</summary>
internal static class CotizacionCampos
{
    public const string Placa = "plate";
    public const string Vin = "vin";
    public const string TipoDocumentoPropietario = "owner_document_type";
    public const string NumeroDocumentoPropietario = "owner_document_number";
    public const string Anio = "vehicle_year";
    public const string Clase = "vehicle_class";
    public const string Combustible = "vehicle_fuel";
    public const string Cilindraje = "vehicle_engine_displacement";
    public const string Pasajeros = "vehicle_passengers";
    public const string NombreOrganismo = "transit_office_name";
    public const string PrefijoSoat = "soat_";
    public const string EstadoSoat = "soat_estado";
}
