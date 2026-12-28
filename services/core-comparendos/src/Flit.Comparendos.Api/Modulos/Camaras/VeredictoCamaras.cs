using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Tiempo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Camaras;

/// <summary>DP 2.0 (S3.5): el cruce con la última copia aceptada del registro.</summary>
internal sealed class VeredictoCamaras(ComparendosDb db, Reloj reloj) : IVeredictoCamaras
{
    public async Task<IReadOnlyDictionary<Guid, VeredictoCamara>> DeAsync(IReadOnlyCollection<HechoCamara> hechos, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(hechos);
        var veredictos = new Dictionary<Guid, VeredictoCamara>();
        if (hechos.Count == 0 || await CorteAsync(ct).ConfigureAwait(false) is not { } corte)
            return veredictos;
        var organismos = hechos.Select(h => h.OrganismoTransitoId).Distinct().ToList();
        var lugares = (await db.OrganismosCamara.AsNoTracking().Where(o => organismos.Contains(o.OrganismoTransitoId)).ToListAsync(ct).ConfigureAwait(false)).ToLookup(o => o.OrganismoTransitoId);
        var camaras = await db.CamarasAutorizadas.AsNoTracking().ToListAsync(ct).ConfigureAwait(false);
        foreach (var delOrganismo in hechos.GroupBy(h => h.OrganismoTransitoId))
        {
            var suyos = lugares[delOrganismo.Key].ToList();
            var suyas = ReglasCamaras.De(suyos, camaras);
            foreach (var hecho in delOrganismo)
                if (ReglasCamaras.Evaluar(hecho, suyos, suyas, corte) is { } veredicto)
                    veredictos[hecho.Clave] = veredicto;
        }

        return veredictos;
    }

    public async Task<DateOnly?> CorteAsync(CancellationToken ct)
    {
        var corte = await db.CamaraCargas.AsNoTracking().Where(c => c.Aceptada).OrderByDescending(c => c.CargadaEn).Select(c => c.Corte).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        return corte is { } instante && ColombiaTime.DayOf(instante) is var dia && dia >= reloj.Hoy.AddDays(-ReglasCamaras.DiasDeUso) ? dia : null;
    }
}
