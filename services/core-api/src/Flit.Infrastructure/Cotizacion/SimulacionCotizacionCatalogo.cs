using Flit.Infrastructure.Persistence;
using Flit.Platform.Sdk;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Tramites.Cotizacion;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.Cotizacion;

/// <summary>Catálogos de la simulación (HU #15310). Solo lee.</summary>
internal sealed class SimulacionCotizacionCatalogo(FlitDbContext context) : ISimulacionCotizacionCatalogo
{
    public async Task<SimulacionTipoTramite?> BuscarTipoAsync(Guid id, CancellationToken ct)
    {
        var tipo = await context.ProcedureTypes.AsNoTracking()
            .Where(t => t.Id == id)
            .Select(t => new { t.Name, t.Family, t.IsActive })
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        return tipo is not null && ProcedureFamilyCodes.FromCode(tipo.Family) is { } familia
            ? new SimulacionTipoTramite(id, tipo.Name, familia, tipo.IsActive)
            : null;
    }

    public async Task<SimulacionCompania?> BuscarCompaniaAsync(Guid id, CancellationToken ct)
    {
        var compania = await context.Tenants.AsNoTracking()
            .Where(t => t.Id == id)
            .Select(t => new { t.LegalName, EsOrganismo = context.TransitOfficeProfiles.Any(p => p.TenantId == t.Id) })
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        return compania is null
            ? null
            : new SimulacionCompania(id, compania.LegalName, Gestiona: id != PlatformTenants.PersonaNatural && !compania.EsOrganismo);
    }

    public async Task<(string? Organismo, CotizacionMatrizClase? Clase)> LeerNombresAsync(Guid? organismoId, Guid? claseId, CancellationToken ct)
    {
        var organismo = organismoId is { } o
            ? await context.TransitOffices.AsNoTracking().Where(x => x.Id == o).Select(x => x.Name).FirstOrDefaultAsync(ct).ConfigureAwait(false)
            : null;
        var clase = claseId is { } c
            ? await context.VehicleTariffClasses.AsNoTracking()
                .Where(x => x.Id == c)
                .Select(x => new CotizacionMatrizClase(x.Id, x.Code, x.Name))
                .FirstOrDefaultAsync(ct).ConfigureAwait(false)
            : null;
        return (organismo, clase);
    }
}
