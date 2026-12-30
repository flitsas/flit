namespace Flit.Admin.Domain.Plataforma.VehicleTariff;

/// <summary>
/// Cadena de clase para el tarifario de compañía (HU #15290):
/// RUNT normalizado → canónico de plataforma → mapa del organismo si nombra distinto.
/// El lookup de tarifa usa siempre el id canónico resultante. Sin mapeo no hay clase usable.
/// </summary>
public interface IVehicleTariffClassResolver
{
    Task<VehicleTariffClassResolution> ResolveAsync(
        VehicleTariffClassResolveRequest request,
        CancellationToken cancellationToken = default);
}
