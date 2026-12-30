using Flit.Tramites.Domain.Tramites.Cotizacion;

namespace Flit.Tramites.Domain.Integration;

/// <summary>
/// Tarifas vigentes para el motor de cotización de compañía (HU #15301). Solo lee; lo que falta llega ausente, nunca
/// en 0. No usa las tarifas de Persona Natural.
/// </summary>
public interface ICotizacionTarifas
{
    Task<CotizacionTarifasLeidas> LeerAsync(CotizacionTarifasConsulta consulta, CancellationToken ct);
}

/// <param name="TenantId">Empresa del trámite. Una empresa sin tarifa propia no hereda la de su compañía principal.</param>
/// <param name="OrganismoId">Organismo ya resuelto y habilitado; null si no se identificó.</param>
/// <param name="ClaseRunt">Clase tal como la dio el RUNT.</param>
public sealed record CotizacionTarifasConsulta(
    Guid TenantId,
    Guid TipoTramiteId,
    int Anio,
    Guid? OrganismoId,
    string? ClaseRunt,
    int? CilindrajeCc);

public sealed record CotizacionTarifasLeidas
{
    /// <summary>Clase canónica activa del mapeo; null si no hay.</summary>
    public required Guid? ClaseCanonicaId { get; init; }

    public required CotizacionOrganismo Organismo { get; init; }

    /// <summary>Null si la empresa no la tiene o el tipo de trámite está inactivo.</summary>
    public required CotizacionTarifa? ServicioFlit { get; init; }

    public required CotizacionSoatTarifaEstado EstadoSoat { get; init; }

    public required CotizacionTarifa? Soat { get; init; }
}
