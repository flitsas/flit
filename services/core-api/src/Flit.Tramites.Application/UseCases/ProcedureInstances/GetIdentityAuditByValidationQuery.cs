using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>
/// Bitácora (solo lectura) de una validación de identidad SIN depender de <c>instanceId</c> — CF-07
/// (Feature #11004, ADR-0036). Equivalente a <see cref="GetIdentityAuditHandler"/> (por-instancia) pero
/// sirve tanto a prevalidaciones standalone como a validaciones de trámite: reutiliza el mismo query
/// (<c>ListIdentityAuditByValidationAsync</c>) y el mismo saneo (sin secretos ni PII cruda). El tenant es
/// la única frontera dura (mismo criterio 404 uniforme, sin filtrar existencia cross-tenant).
/// Autorización: genérica del módulo (D2) — cualquier usuario autenticado del tenant, no solo SuperAdmin.
/// </summary>
public sealed class GetIdentityAuditByValidationHandler(IProcedureInstanceRepository repo)
{
    public Task<(IdentityAuditResponse? Result, string? Error)> HandleAsync(
        Guid tenantId, Guid validationId, CancellationToken ct = default) =>
        LeerAsync(tenantId, validationId, conSoporte: false, ct);

    /// <summary>Bug #15224 — además de la bitácora, la vista de soporte. El llamador DEBE haber verificado que es Super Admin.</summary>
    public Task<(IdentityAuditResponse? Result, string? Error)> HandleConSoporteAsync(
        Guid tenantId, Guid validationId, CancellationToken ct = default) =>
        LeerAsync(tenantId, validationId, conSoporte: true, ct);

    private async Task<(IdentityAuditResponse? Result, string? Error)> LeerAsync(
        Guid tenantId, Guid validationId, bool conSoporte, CancellationToken ct)
    {
        var v = await repo.GetBiometricByIdAsync(validationId, ct);
        if (v is null || v.TenantId != tenantId)
            return (null, "not_found");

        var events = await repo.ListIdentityAuditByValidationAsync(validationId, ct);
        var dtos = IdentityAuditEventMapper.ToDtos(events);
        await IdentidadVencidaHitos.AgregarABitacoraAsync(repo, dtos, v, ct);

        // Sin instanceId no aplica el concepto de "referenciada desde OTRO trámite" (eso solo tiene
        // sentido cuando se consulta relativo a una instancia concreta): siempre false aquí.
        var soporte = conSoporte ? IdentitySoporteMapper.Crear(v, events) : null;
        return (new IdentityAuditResponse(validationId, dtos, Soporte: soporte), null);
    }
}
