using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.OtRules;

/// <summary>
/// Lee <c>validate_soat_with_runt</c> de las políticas operativas de la compañía.
/// <c>true</c> = opción activa: permite continuar aunque el SOAT no esté vigente.
/// Sin fila de políticas (o <c>false</c>) la opción está apagada y un SOAT no vigente bloquea.
/// </summary>
/// <remarks>
/// La tabla tiene RLS por <c>app.current_tenant_id</c>. El envío unitario suele ir en una petición
/// con esa compañía; el worker del cambio masivo no. Sin <see cref="TenantRlsScope"/> la consulta
/// no ve la fila, <c>FirstOrDefault</c> de un bool es <c>false</c> y el lote bloquea aunque el
/// switch esté activo (el gestor sí puede enviar el mismo trámite a mano).
/// </remarks>
internal sealed class SoatRuntValidationPolicy(FlitDbContext db) : ISoatRuntValidationPolicy
{
    public Task<bool> IsEnabledAsync(Guid tenantId, CancellationToken ct = default) =>
        TenantRlsScope.ExecuteAsync(
            db,
            tenantId,
            async () => await db.TenantOperationalPolicies
                .AsNoTracking()
                .Where(p => p.TenantId == tenantId)
                .Select(p => p.ValidateSoatWithRunt)
                .FirstOrDefaultAsync(ct)
                .ConfigureAwait(false),
            ct);
}
