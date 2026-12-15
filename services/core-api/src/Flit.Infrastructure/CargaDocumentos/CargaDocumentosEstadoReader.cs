using Flit.Infrastructure.Persistence;
using Flit.Tramites.Domain.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.CargaDocumentos;

/// <summary>
/// Épica #14676 (HU #14994) — <see cref="ICargaDocumentosEstadoReader"/> con UNA consulta lean (sin Include) acotada por
/// id y por tenant de cada referencia. No hay bloqueo a nivel de trámite hoy: el choque con el cliente externo (FLITO,
/// «gana quien carga primero») es por TIPO de documento y se informa como ya cargado en la consulta de faltantes.
/// </summary>
internal sealed class CargaDocumentosEstadoReader(FlitDbContext db) : ICargaDocumentosEstadoReader
{
    public Task<IReadOnlyList<TramiteEstadoLectura>> LeerEstadosAsync(
        IReadOnlyCollection<ProcedureInstanceRef> refs, bool cruzaTenants, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(refs);
        if (refs.Count == 0)
            return Task.FromResult<IReadOnlyList<TramiteEstadoLectura>>([]);

        var ids = refs.Select(r => r.Id).Distinct().ToList();
        var tenants = refs.Select(r => r.TenantId).Distinct().ToList();

        return CargaDocumentosLecturaCruzada.EjecutarAsync<IReadOnlyList<TramiteEstadoLectura>>(
            db,
            cruzaTenants,
            async () =>
            {
                var filas = await db.ProcedureInstances
                    .AsNoTracking()
                    .Where(p => p.DeletedAt == null && ids.Contains(p.Id) && tenants.Contains(p.TenantId))
                    .Select(p => new { p.Id, p.TenantId, p.Status, p.SubsanacionActiva })
                    .ToListAsync(ct)
                    .ConfigureAwait(false);

                // Defensa: el par (id, tenant) debe ser el de una referencia visible, no solo cada columna por separado.
                var pares = refs.Select(r => (r.Id, r.TenantId)).ToHashSet();
                return filas
                    .Where(f => pares.Contains((f.Id, f.TenantId)))
                    .Select(f => new TramiteEstadoLectura(f.Id, f.Status, f.SubsanacionActiva))
                    .ToList();
            },
            ct);
    }
}
