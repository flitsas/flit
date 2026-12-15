using Flit.Infrastructure.Persistence;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.CargaDocumentos;

/// <summary>
/// Épica #14676 (HU #14992) — <see cref="ICargaDocumentosFaltantesReader"/>: el grafo de los trámites en UNA consulta dividida
/// (instancia + tipo + actores + field values + participantes + adjuntos: un número fijo de sentencias, no una por trámite) y
/// las prendas vigentes de todos en otra. Solo lectura (<c>AsNoTracking</c>), acotado por id y por tenant de cada referencia.
/// </summary>
internal sealed class CargaDocumentosFaltantesReader(FlitDbContext db) : ICargaDocumentosFaltantesReader
{
    public Task<IReadOnlyList<TramiteParaFaltantes>> LeerAsync(
        IReadOnlyCollection<ProcedureInstanceRef> refs, bool cruzaTenants, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(refs);
        if (refs.Count == 0)
            return Task.FromResult<IReadOnlyList<TramiteParaFaltantes>>([]);

        var ids = refs.Select(r => r.Id).Distinct().ToList();
        var tenants = refs.Select(r => r.TenantId).Distinct().ToList();
        var pares = refs.Select(r => (r.Id, r.TenantId)).ToHashSet();

        return CargaDocumentosLecturaCruzada.EjecutarAsync<IReadOnlyList<TramiteParaFaltantes>>(
            db,
            cruzaTenants,
            async () =>
            {
                var instancias = await db.ProcedureInstances
                    .AsNoTracking()
                    .AsSplitQuery()
                    .Include(p => p.ProcedureType)
                    .Include(p => p.Actors)
                    .Include(p => p.FieldValues)
                    .Include(p => p.Participants)
                    .Include(p => p.Attachments)
                    .Where(p => p.DeletedAt == null && ids.Contains(p.Id) && tenants.Contains(p.TenantId))
                    .ToListAsync(ct)
                    .ConfigureAwait(false);
                instancias = [.. instancias.Where(i => pares.Contains((i.Id, i.TenantId)))];

                var prendas = await db.ProcedureInstancePrendas
                    .AsNoTracking()
                    .Where(p => ids.Contains(p.ProcedureInstanceId)
                                && tenants.Contains(p.TenantId)
                                && p.Estado == PrendaEstado.Vigente)
                    .OrderBy(p => p.CreatedAt)
                    .ToListAsync(ct)
                    .ConfigureAwait(false);
                var prendasPorInstancia = prendas.ToLookup(p => p.ProcedureInstanceId);

                return instancias
                    .Select(i => new TramiteParaFaltantes(i, [.. prendasPorInstancia[i.Id]]))
                    .ToList();
            },
            ct);
    }
}
