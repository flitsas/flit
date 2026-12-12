using Flit.Admin.Domain.OtClientProcedures;
using Flit.Infrastructure.OtClientProcedures;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Security;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Modules.Security.Domain.UserManagement;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Confirmacion;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Flit.Infrastructure.CargaDocumentos;

/// <summary>
/// HU #15004 (Épica #14676, ADR-0100 §7) — <see cref="ICargaDocumentosAccesoDueno"/>: revalida con el estado ACTUAL de la base (no con
/// el JWT con el que se creó el lote) que el dueño conserva acceso al trámite antes de adjuntar:
/// <list type="bullet">
///   <item><b>El dueño</b>: usuario activo, sin suspensión temporal vigente en la compañía del lote y con membresía activa en ella
///   (o rol <c>SuperAdmin</c> activo si el lote lo creó un Super Admin). Cacheado 60 s por lote (misma regla del lote de consolidados).</item>
///   <item><b>Trámite de la compañía del lote</b> (Gestor, Super Admin): existe, sin borrado lógico, de esa compañía.</item>
///   <item><b>Trámite de una compañía cliente</b> (OT): sigue en la bandeja del organismo (<see cref="IOtClientProcedureConsolidadoContext"/>)
///   y dentro del alcance de clientes del dueño, leído por su id (el worker no tiene <c>HttpContext</c>).</item>
/// </list>
/// Falla cerrado: dueño sin usuario (principal no usuario), sin organismo resoluble o trámite fuera de alcance ⇒ <c>false</c>. Un error
/// de base se PROPAGA (fallo técnico: el archivo se reintenta), nunca se vuelve «sin acceso». Sin logs.
/// </summary>
internal sealed class CargaDocumentosAccesoDueno(
    FlitDbContext db,
    IMemoryCache cache,
    IOtClientProcedureRepository bandeja,
    IOtClientProcedureConsolidadoContext bandejaContexto) : ICargaDocumentosAccesoDueno
{
    internal static readonly TimeSpan DuracionCache = TimeSpan.FromSeconds(60);

    private const string UsuarioActivo = "active";

    public async Task<bool> TieneAccesoAsync(
        CargaDocumentosBatch lote, Guid instanceId, Guid instanceTenantId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lote);
        if (lote.RequestedByUserId is not { } usuario)
            return false;

        var esSuperAdmin = (lote.RequestedRoleCode ?? string.Empty)
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Contains(AdminRoleCodes.SuperAdmin, StringComparer.Ordinal);

        var dueñoVigente = await CacheadoAsync(
            $"carga-documentos-acceso:{lote.Id:N}",
            c => esSuperAdmin ? EsSuperAdminActivoAsync(usuario, c) : MembresiaActivaAsync(usuario, lote.TenantId, c),
            ct).ConfigureAwait(false);
        if (!dueñoVigente)
            return false;

        if (instanceTenantId == lote.TenantId)
            return await db.ProcedureInstances.AsNoTracking()
                .AnyAsync(p => p.Id == instanceId && p.TenantId == instanceTenantId && p.DeletedAt == null, ct).ConfigureAwait(false);

        // Trámite de una compañía cliente: solo el OT lo ve. Alcance de clientes del dueño (por id) y bandeja del organismo.
        var organismo = await bandeja.ResolveTransitOfficeIdAsync(lote.TenantId, null, ct).ConfigureAwait(false);
        if (organismo is not { } organismoId || organismoId == Guid.Empty)
            return false;

        if (!esSuperAdmin)
        {
            var restriccion = await OtUserClientScopeReader.ReadAsync(db, usuario, organismoId, ct).ConfigureAwait(false);
            if (restriccion is not null && !restriccion.Contains(instanceTenantId))
                return false;
        }

        var acceso = await bandejaContexto.ResolverAccesoAsync(lote.TenantId, instanceId, null, ct).ConfigureAwait(false);
        return acceso is not null && acceso.ClientTenantId == instanceTenantId;
    }

    private async Task<bool> CacheadoAsync(string clave, Func<CancellationToken, Task<bool>> calcular, CancellationToken ct)
    {
        if (cache.TryGetValue(clave, out bool valor))
            return valor;

        valor = await calcular(ct).ConfigureAwait(false);
        cache.Set(clave, valor, DuracionCache);
        return valor;
    }

    private Task<bool> UsuarioActivoAsync(Guid userId, CancellationToken ct) =>
        db.Users.AsNoTracking().AnyAsync(u => u.Id == userId && u.DeletedAt == null && u.Status == UsuarioActivo, ct);

    private IQueryable<AsignacionActiva> RolesActivos(Guid userId) =>
        from a in db.UserRoleAssignments.AsNoTracking()
        join r in db.Roles.AsNoTracking() on a.RoleId equals r.Id
        where a.UserId == userId && a.DeletedAt == null && r.DeletedAt == null && r.IsActive
        select new AsignacionActiva { TenantId = a.TenantId, Code = r.Code };

    private async Task<bool> MembresiaActivaAsync(Guid userId, Guid compania, CancellationToken ct) =>
        await UsuarioActivoAsync(userId, ct).ConfigureAwait(false)
        && !await db.UserTempSuspensions.AsNoTracking()
            .Where(UserTempSuspension.VigenteEn(DateTimeOffset.UtcNow))
            .AnyAsync(s => s.UserId == userId && s.TenantId == compania, ct).ConfigureAwait(false)
        && (await RolesActivos(userId).AnyAsync(r => r.TenantId == compania, ct).ConfigureAwait(false)
            || await RolesActivos(userId).AnyAsync(r => r.Code == AdminRoleCodes.SuperAdmin, ct).ConfigureAwait(false));

    private async Task<bool> EsSuperAdminActivoAsync(Guid userId, CancellationToken ct)
    {
        if (!await UsuarioActivoAsync(userId, ct).ConfigureAwait(false))
            return false;

        var companias = RolesActivos(userId).Where(r => r.Code == AdminRoleCodes.SuperAdmin).Select(r => r.TenantId);
        return await companias.AnyAsync(ct).ConfigureAwait(false)
            && !await db.UserTempSuspensions.AsNoTracking()
                .Where(UserTempSuspension.VigenteEn(DateTimeOffset.UtcNow))
                .AnyAsync(s => s.UserId == userId && companias.Contains(s.TenantId), ct).ConfigureAwait(false);
    }

    /// <summary>Proyección con inicializador (no constructor): EF traduce los filtros posteriores sobre sus miembros.</summary>
    private sealed class AsignacionActiva
    {
        public Guid TenantId { get; init; }

        public string Code { get; init; } = string.Empty;
    }
}
