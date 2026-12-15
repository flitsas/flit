using Flit.Infrastructure.Persistence;
using Flit.Tramites.Domain.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.CargaDocumentos;

/// <summary>
/// Épica #14676 (HU #14993) — <see cref="ICargaDocumentosReferenciaReader"/>: UNA consulta lean (solo columnas de la
/// referencia, <c>AsNoTracking</c>) acotada al tenant del principal. Sin <c>IgnoreQueryFilters</c> ni lectura cruzada.
/// </summary>
internal sealed class CargaDocumentosReferenciaReader(FlitDbContext db) : ICargaDocumentosReferenciaReader
{
    /// <summary>Tope defensivo de candidatos: una placa con muchísimo historial no vuelve la consulta ilimitada.</summary>
    private const int MaxCandidatos = 1000;

    public async Task<IReadOnlyList<ProcedureInstanceRef>> BuscarAsync(
        Guid tenantId,
        IReadOnlyCollection<string> ids,
        IReadOnlyCollection<string> placas,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(placas);
        if (tenantId == Guid.Empty || (ids.Count == 0 && placas.Count == 0))
            return [];

        var idList = ids.ToList();
        var placaList = placas.ToList();

        var filas = await db.ProcedureInstances
            .AsNoTracking()
            .Where(p => p.DeletedAt == null
                        && p.TenantId == tenantId
                        && (idList.Contains(p.ReferenceNumber.ToUpper())
                            || (p.Plate != null && placaList.Contains(p.Plate.ToUpper().Replace(" ", "").Replace("-", "")))))
            .Select(p => new { p.Id, p.TenantId, p.ReferenceNumber, p.Plate })
            .Take(MaxCandidatos)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return filas.Select(f => new ProcedureInstanceRef(f.Id, f.TenantId, f.ReferenceNumber, f.Plate)).ToList();
    }
}
