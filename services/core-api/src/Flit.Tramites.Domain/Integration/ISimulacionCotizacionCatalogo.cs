using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Tramites.Cotizacion;

namespace Flit.Tramites.Domain.Integration;

/// <summary>Catálogos que necesita una simulación de cotización (HU #15310). Solo lee; no conoce trámites.</summary>
public interface ISimulacionCotizacionCatalogo
{
    /// <summary>Null si no existe.</summary>
    Task<SimulacionTipoTramite?> BuscarTipoAsync(Guid id, CancellationToken ct);

    /// <summary>Null si no existe.</summary>
    Task<SimulacionCompania?> BuscarCompaniaAsync(Guid id, CancellationToken ct);

    /// <summary>Nombres actuales del organismo y de la clase de tarifa; null el que no se pida o no exista.</summary>
    Task<(string? Organismo, CotizacionMatrizClase? Clase)> LeerNombresAsync(Guid? organismoId, Guid? claseId, CancellationToken ct);
}

public sealed record SimulacionTipoTramite(Guid Id, string Nombre, ProcedureFamily Familia, bool Activo);

/// <param name="Gestiona">False para Persona Natural y para un organismo de tránsito: no hacen trámites de compañía.</param>
public sealed record SimulacionCompania(Guid Id, string Nombre, bool Gestiona);
