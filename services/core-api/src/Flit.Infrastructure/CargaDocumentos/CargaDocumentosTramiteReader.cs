using Flit.Infrastructure.Persistence;
using Flit.Tramites.Domain.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.CargaDocumentos;

/// <summary>
/// Épica #14676 (HU #14997) — <see cref="ICargaDocumentosTramiteReader"/>: UNA consulta lean por llamada, sin grafo ni N+1.
/// <list type="bullet">
///   <item><c>LeerDatosAsync</c>: solo sobre trámites que la visibilidad ya resolvió; acota por id Y por tenant de cada referencia.</item>
///   <item><c>BuscarCandidatosAsync</c>: devuelve ids para que el llamador los pase por la visibilidad. Con <c>tenantId</c>
///   (Gestor, Super Admin) acota a esa compañía; sin él (OT) lee entre compañías cliente con la misma lectura cruzada que el
///   resto de la carga masiva. Tope de 500 filas: una referencia no debe poder volcar la tabla.</item>
/// </list>
/// </summary>
internal sealed class CargaDocumentosTramiteReader(FlitDbContext db) : ICargaDocumentosTramiteReader
{
    private const int MaxCandidatos = 500;

    public Task<IReadOnlyList<TramiteDatosLote>> LeerDatosAsync(
        IReadOnlyCollection<ProcedureInstanceRef> refs, bool cruzaTenants, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(refs);
        if (refs.Count == 0)
            return Task.FromResult<IReadOnlyList<TramiteDatosLote>>([]);

        var ids = refs.Select(r => r.Id).Distinct().ToList();
        var tenants = refs.Select(r => r.TenantId).Distinct().ToList();
        var pares = refs.Select(r => (r.Id, r.TenantId)).ToHashSet();

        return CargaDocumentosLecturaCruzada.EjecutarAsync<IReadOnlyList<TramiteDatosLote>>(
            db,
            cruzaTenants,
            async () =>
            {
                var filas = await db.ProcedureInstances.AsNoTracking()
                    .Where(p => p.DeletedAt == null && ids.Contains(p.Id) && tenants.Contains(p.TenantId))
                    .Select(p => new { p.Id, p.TenantId, TypeCode = db.ProcedureTypes.Where(t => t.Id == p.ProcedureTypeId).Select(t => t.Code).FirstOrDefault(), p.Vin })
                    .ToListAsync(ct)
                    .ConfigureAwait(false);

                // Defensa: el par (id, tenant) debe ser el de una referencia visible.
                return filas
                    .Where(f => pares.Contains((f.Id, f.TenantId)))
                    .Select(f => new TramiteDatosLote(f.Id, f.TypeCode ?? string.Empty, f.Vin))
                    .ToList();
            },
            ct);
    }

    public Task<IReadOnlyList<TramiteCandidato>> BuscarCandidatosAsync(
        IReadOnlyCollection<string> referencias,
        IReadOnlyCollection<string> placas,
        Guid? tenantId,
        bool cruzaTenants,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(referencias);
        ArgumentNullException.ThrowIfNull(placas);
        if (referencias.Count == 0 && placas.Count == 0)
            return Task.FromResult<IReadOnlyList<TramiteCandidato>>([]);

        var refs = referencias.ToList();
        var plates = placas.ToList();

        return CargaDocumentosLecturaCruzada.EjecutarAsync<IReadOnlyList<TramiteCandidato>>(
            db,
            cruzaTenants,
            async () =>
            {
                var consulta = db.ProcedureInstances.AsNoTracking().Where(p => p.DeletedAt == null);
                if (tenantId is { } tenant)
                    consulta = consulta.Where(p => p.TenantId == tenant);

                // La placa de la base puede traer espacios o guiones; la comparación es sobre la forma normalizada.
                var filas = await consulta
                    .Where(p => refs.Contains(p.ReferenceNumber.ToUpper())
                        || (p.Plate != null && plates.Contains(p.Plate.Replace("-", "").Replace(" ", "").ToUpper())))
                    .Take(MaxCandidatos)
                    .Select(p => new { p.Id, p.TenantId, p.ReferenceNumber, p.Plate })
                    .ToListAsync(ct)
                    .ConfigureAwait(false);

                return filas.Select(f => new TramiteCandidato(f.Id, f.TenantId, f.ReferenceNumber, f.Plate)).ToList();
            },
            ct);
    }
}
