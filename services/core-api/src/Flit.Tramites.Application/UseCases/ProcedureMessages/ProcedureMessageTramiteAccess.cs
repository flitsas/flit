using Flit.Queries.Domain.Tenancy;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.ProcedureMessages;

/// <summary>
/// Desenlace del acceso al trámite antes de tocar el muro. <see cref="Error"/> <c>null</c> = acceso concedido.
/// <see cref="ProcedureTenantId"/> es el dueño del trámite cuando se pudo resolver (lo usa la auditoría de red).
/// </summary>
public sealed record ProcedureMessageTramiteAccessResult(string? Error, Guid? ProcedureTenantId);

/// <summary>
/// Épica #14775 (F#15070 HU #15073, F#15071 HU #15079) — acceso al trámite de las rutas del muro del gestor y de la red,
/// con las MISMAS llamadas que el detalle (decisión D-quien): paridad con <see cref="ProcedureInstances.GetProcedureInstanceHandler"/>
/// (<c>GET /api/v1/tramites/instances/{id}</c>) y con <see cref="ProcedureInstances.NetworkGetProcedureInstanceHandler"/>
/// (<c>GET /api/v1/tramites/network/instances/{id}</c>). Es la segunda capa tras <c>FamilyReadEnforcementMiddleware</c>.
/// <para>Uso de ejemplo: <c>await access.ForGestorAsync(id, tenantId, ct)</c> ⇒ <c>Error = "family_forbidden"</c> si la
/// empresa no tiene el <c>.read</c> de la familia del trámite.</para>
/// </summary>
public sealed class ProcedureMessageTramiteAccess(
    IProcedureInstanceRepository repo,
    IProcedureFamilyPermissionGate? familyPermissions = null)
{
    public const string NotFound = "not_found";
    public const string FamilyForbidden = "family_forbidden";

    /// <summary>
    /// Acceso de la empresa gestora: el mismo predicado que <c>GetByIdWithDetailsAsync(id, tenantId)</c> del detalle
    /// (<c>Id + TenantId + no eliminado</c>, sin el grafo) y el mismo gate de familia.
    /// </summary>
    public async Task<ProcedureMessageTramiteAccessResult> ForGestorAsync(Guid id, Guid tenantId, CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty)
            return new(NotFound, null);

        var instance = await repo.GetByIdAsync(id, tenantId, ct).ConfigureAwait(false);
        if (instance is null)
            return new(NotFound, null);
        if (familyPermissions is not null && !familyPermissions.CanRead(instance.Family))
            return new(FamilyForbidden, instance.TenantId);

        return new(null, instance.TenantId);
    }

    /// <summary>
    /// Acceso de la cabeza de red: <see cref="NetworkScopePolicy.Validate"/> (403 <c>network_scope_required</c>), el mismo
    /// <c>WhereTenantInScope</c> que el detalle de red (<see cref="IProcedureInstanceRepository.GetByIdInScopeAsync"/>) y el
    /// mismo gate de familia.
    /// </summary>
    public async Task<ProcedureMessageTramiteAccessResult> ForRedAsync(Guid id, TenantScope? scope, CancellationToken ct = default)
    {
        if (NetworkScopePolicy.Validate(scope) is { } scopeError)
            return new(scopeError, null);

        var instance = await repo.GetByIdInScopeAsync(id, scope!, ct).ConfigureAwait(false);
        if (instance is null)
            return new(NotFound, null);
        if (familyPermissions is not null && !familyPermissions.CanRead(instance.Family))
            return new(FamilyForbidden, instance.TenantId);

        return new(null, instance.TenantId);
    }
}
