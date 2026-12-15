using Flit.Infrastructure.Persistence;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.CargaDocumentos;

/// <summary>
/// Épica #14676 (HU #15066) — <see cref="ICargaLicenciasOtLector"/>: DOS consultas lean (trámites y adjuntos) para todo el conjunto,
/// con la lectura cruzada del OT (sin RLS) y SIEMPRE acotadas al par (id, tenant) de cada referencia congelada del lote. La licencia
/// vigente es el adjunto <c>licencia_transito</c> no histórico (el más reciente si por un error hubiera más de uno).
/// </summary>
internal sealed class CargaLicenciasOtLector(FlitDbContext db) : ICargaLicenciasOtLector
{
    public Task<IReadOnlyList<LicenciaTramiteLectura>> LeerAsync(
        IReadOnlyCollection<ProcedureInstanceRef> refs, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(refs);
        if (refs.Count == 0)
            return Task.FromResult<IReadOnlyList<LicenciaTramiteLectura>>([]);

        var ids = refs.Select(r => r.Id).Distinct().ToList();
        var tenants = refs.Select(r => r.TenantId).Distinct().ToList();
        var pares = refs.Select(r => (r.Id, r.TenantId)).ToHashSet();
        var tipo = AdjuntarLicenciaTransitoHandler.Tipo;

        return CargaDocumentosLecturaCruzada.EjecutarAsync<IReadOnlyList<LicenciaTramiteLectura>>(
            db,
            cruzaTenants: true,
            async () =>
            {
                var filas = await db.ProcedureInstances.AsNoTracking()
                    .Where(p => p.DeletedAt == null && ids.Contains(p.Id) && tenants.Contains(p.TenantId))
                    .Select(p => new { p.Id, p.TenantId, p.Status })
                    .ToListAsync(ct).ConfigureAwait(false);
                var validas = filas.Where(f => pares.Contains((f.Id, f.TenantId))).ToList();

                var adjuntos = await db.ProcedureInstanceAttachments.AsNoTracking()
                    .Where(a => ids.Contains(a.ProcedureInstanceId) && tenants.Contains(a.TenantId) && !a.IsHistorico && a.Tipo == tipo)
                    .Select(a => new { a.Id, a.ProcedureInstanceId, a.TenantId, a.Filename, a.SizeBytes, a.Source, a.Provider, a.UploadedAt, a.UploadedBy })
                    .ToListAsync(ct).ConfigureAwait(false);
                var vigentes = adjuntos
                    .Where(a => pares.Contains((a.ProcedureInstanceId, a.TenantId)))
                    .GroupBy(a => a.ProcedureInstanceId)
                    .ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.UploadedAt).First());

                return validas
                    .Select(f => new LicenciaTramiteLectura(
                        f.Id, f.TenantId, f.Status,
                        vigentes.TryGetValue(f.Id, out var a)
                            ? new LicenciaVigenteLectura(a.Id, a.Filename, a.SizeBytes, a.Source, a.Provider, a.UploadedAt, a.UploadedBy)
                            : null))
                    .ToList();
            },
            ct);
    }
}
