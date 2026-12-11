using Flit.Infrastructure.Persistence.Entities.Security;
using Flit.Modules.Security.Domain.Auth;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Infrastructure.Persistence.Repositories;

public sealed class InvitationRepository(IIdentityDb db) : IInvitationRepository
{
    public Task<bool> ExistsPendingAsync(string email, CancellationToken cancellationToken)
    {
        // HU #13811: global, sin filtrar por compañía (antes era única por tenant).
        var normalizedEmail = EmailNormalizer.Normalize(email);
        return db.UserInvitations.AnyAsync(
            x => x.Email == normalizedEmail && x.Status == "pending",
            cancellationToken);
    }

    public Task<bool> UserExistsWithEmailAsync(string email, CancellationToken cancellationToken)
    {
        // HU #13810: la base solo guarda la forma canónica (DDL 149); se compara contra ella.
        var normalizedEmail = EmailNormalizer.Normalize(email);
        return db.Users.AnyAsync(u => u.Email == normalizedEmail && u.DeletedAt == null, cancellationToken);
    }

    public Task<bool> RoleExistsInTenantAsync(Guid tenantId, Guid roleId, CancellationToken cancellationToken)
    {
        // HU #10505 / ADR-0023: security.roles es un catálogo GLOBAL (sin tenant_id). El rol
        // asignable en una invitación ya no se valida contra el tenant, sino contra el catálogo
        // global (existe, activo, no borrado). tenantId se conserva en la firma de
        // IInvitationRepository para no romper otros consumidores fuera de esta HU.
        // HU #13441: un rol propio de otra compañía (tenant_id distinto) no es asignable; los globales (NULL) sí.
        return db.Roles.AnyAsync(
            x => x.Id == roleId && x.IsActive && x.DeletedAt == null && (x.TenantId == null || x.TenantId == tenantId),
            cancellationToken);
    }

    public async Task<Guid> CreateAsync(UserInvitationData invitation, CancellationToken cancellationToken)
    {
        var entity = new UserInvitation
        {
            Id = Guid.CreateVersion7(),
            TenantId = invitation.TenantId,
            Email = invitation.Email,
            FullName = invitation.FullName,
            // El primer rol seleccionado queda como "primario" en la columna singular (HU #10506:
            // se conserva por compatibilidad con consumidores que aún leen un único RoleId; la
            // fuente completa de N roles es la tabla puente invitation_roles).
            RoleId = invitation.RoleIds.Count > 0 ? invitation.RoleIds[0] : null,
            TokenHash = invitation.TokenHash,
            Status = "pending",
            InvitedBy = invitation.InvitedBy,
            CreatedAt = DateTimeOffset.UtcNow,
            RowVersion = 0,
        };

        db.UserInvitations.Add(entity);

        foreach (var roleId in invitation.RoleIds)
        {
            db.InvitationRoles.Add(new InvitationRole
            {
                Id = Guid.CreateVersion7(),
                TenantId = invitation.TenantId,
                InvitationId = entity.Id,
                RoleId = roleId,
                CreatedAt = entity.CreatedAt,
                RowVersion = 0,
            });
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsPendingUniqueViolation(ex))
        {
            // HU #13811 — red de la carrera: dos compañías invitan el mismo correo a la vez; el handler ya
            // pre-valida con ExistsPendingAsync y uq_user_invitations_email_pending decide al segundo.
            db.ChangeTracker.Clear();
            throw new InvitationAlreadyPendingException();
        }

        return entity.Id;
    }

    public async Task<PendingInvitation?> FindPendingByTokenHashAsync(
        string tokenHash,
        CancellationToken cancellationToken)
    {
        var entity = await db.UserInvitations
            .AsNoTracking()
            .Where(x => x.TokenHash == tokenHash && x.Status == "pending")
            .Select(x => new { x.Id, x.TenantId, x.Email, x.FullName, x.InvitedBy })
            .FirstOrDefaultAsync(cancellationToken);

        if (entity is null)
            return null;

        var roleIds = await db.InvitationRoles
            .AsNoTracking()
            // HU #12964: sin este filtro volvían los roles que el DDL 55 cerró en soft-delete, y la
            // activación creaba una asignación de más.
            .Where(r => r.InvitationId == entity.Id && r.DeletedAt == null)
            .Select(r => r.RoleId)
            .ToListAsync(cancellationToken);

        return new PendingInvitation(entity.Id, entity.TenantId, entity.Email, entity.FullName, roleIds, entity.InvitedBy);
    }

    public async Task<IReadOnlyList<PendingInvitationSummary>> ListPendingByTenantAsync(
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        return await db.UserInvitations
            .AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.Status == "pending")
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new PendingInvitationSummary(x.Id, x.Email, x.FullName, x.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<InvitationForResend?> FindForResendAsync(
        Guid invitationId, Guid? scopeTenantId, CancellationToken cancellationToken)
    {
        var query = db.UserInvitations.AsNoTracking().Where(x => x.Id == invitationId);

        if (scopeTenantId is { } tenantId)
            query = query.Where(x => x.TenantId == tenantId);

        return await query
            .Select(x => new InvitationForResend(x.Id, x.TenantId, x.Email, x.FullName, x.Status, x.LastSentAt))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task UpdateResendAsync(
        Guid invitationId, string tokenHash, DateTimeOffset lastSentAt, Guid resentBy, CancellationToken cancellationToken)
    {
        var entity = await db.UserInvitations.FirstAsync(x => x.Id == invitationId, cancellationToken);

        entity.TokenHash = tokenHash;
        entity.LastSentAt = lastSentAt;
        entity.UpdatedAt = lastSentAt;
        entity.UpdatedBy = resentBy;

        await db.SaveChangesAsync(cancellationToken);
    }

    public Task<InvitationStatusInfo?> FindByIdAsync(Guid invitationId, CancellationToken cancellationToken) =>
        db.UserInvitations
            .AsNoTracking()
            .Where(x => x.Id == invitationId)
            .Select(x => new InvitationStatusInfo(x.Id, x.TenantId, x.Status))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task CancelAsync(Guid invitationId, Guid cancelledBy, CancellationToken cancellationToken)
    {
        var entity = await db.UserInvitations
            .FirstOrDefaultAsync(x => x.Id == invitationId, cancellationToken);

        if (entity is null)
            return;

        var now = DateTimeOffset.UtcNow;
        entity.Status = "cancelled";
        entity.UpdatedAt = now;
        entity.UpdatedBy = cancelledBy;

        // ADR-0048: "cancelled" es un estado vivo y reversible, NO un soft-delete — ya no se
        // marca DeletedAt/DeletedBy (antes lo hacía). El trigger tr_user_invitations_audit sigue
        // registrando este UPDATE.
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<InvitationForReactivate?> FindForReactivateAsync(
        Guid invitationId, Guid? scopeTenantId, CancellationToken cancellationToken)
    {
        var query = db.UserInvitations.AsNoTracking().Where(x => x.Id == invitationId);

        if (scopeTenantId is { } tenantId)
            query = query.Where(x => x.TenantId == tenantId);

        var entity = await query
            .Select(x => new { x.Id, x.TenantId, x.Email, x.FullName, x.Status, x.LastSentAt, x.RoleId })
            .FirstOrDefaultAsync(cancellationToken);

        if (entity is null)
            return null;

        var roleIds = await db.InvitationRoles
            .AsNoTracking()
            // HU #12964: sin este filtro volvían los roles que el DDL 55 cerró en soft-delete, y la
            // activación creaba una asignación de más.
            .Where(r => r.InvitationId == entity.Id && r.DeletedAt == null)
            .Select(r => r.RoleId)
            .ToListAsync(cancellationToken);

        // Datos anteriores a la tabla puente invitation_roles (HU #10506): sin filas ahí, el
        // único rol vive en la columna singular RoleId.
        if (roleIds.Count == 0 && entity.RoleId is { } singleRoleId)
            roleIds.Add(singleRoleId);

        return new InvitationForReactivate(
            entity.Id, entity.TenantId, entity.Email, entity.FullName, entity.Status, entity.LastSentAt, roleIds);
    }

    public async Task ReactivateAsync(
        Guid invitationId,
        string tokenHash,
        DateTimeOffset reactivatedAt,
        Guid reactivatedBy,
        CancellationToken cancellationToken)
    {
        var entity = await db.UserInvitations.FirstAsync(x => x.Id == invitationId, cancellationToken);

        entity.Status = "pending";
        entity.TokenHash = tokenHash;
        entity.LastSentAt = reactivatedAt;
        entity.UpdatedAt = reactivatedAt;
        entity.UpdatedBy = reactivatedBy;

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsPendingUniqueViolation(ex))
        {
            // Red de la condición de carrera: el handler ya pre-valida con ExistsPendingAsync,
            // pero entre esa lectura y este UPDATE otra invitación pudo volverse "pending" para
            // el mismo correo — uq_user_invitations_email_pending (HU #13809) revienta con
            // 23505 y se traduce a la misma excepción de dominio que el chequeo previo.
            db.Entry(entity).State = EntityState.Unchanged;
            throw new InvitationAlreadyPendingException();
        }
    }

    private const string PendingUniqueIndex = "uq_user_invitations_email_pending";

    private static bool IsPendingUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException pg
        && pg.SqlState == PostgresErrorCodes.UniqueViolation
        && pg.ConstraintName == PendingUniqueIndex;

    public async Task<InvitationForEdit?> FindForEditAsync(
        Guid invitationId, Guid? scopeTenantId, CancellationToken cancellationToken)
    {
        var query = db.UserInvitations.AsNoTracking().Where(x => x.Id == invitationId);

        if (scopeTenantId is { } tenantId)
            query = query.Where(x => x.TenantId == tenantId);

        var entity = await query
            .Select(x => new { x.Id, x.TenantId, x.Status, x.RoleId })
            .FirstOrDefaultAsync(cancellationToken);

        if (entity is null)
            return null;

        var roleIds = await db.InvitationRoles
            .AsNoTracking()
            .Where(r => r.InvitationId == entity.Id && r.DeletedAt == null)
            .Select(r => r.RoleId)
            .ToListAsync(cancellationToken);

        if (roleIds.Count == 0 && entity.RoleId is { } single)
            roleIds.Add(single);

        return new InvitationForEdit(entity.Id, entity.TenantId, entity.Status, roleIds);
    }

    public async Task<bool> ReplaceRolesAsync(
        Guid invitationId, IReadOnlyList<Guid> roleIds, Guid updatedBy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(roleIds);

        // Con Npgsql la transacción de usuario corre DENTRO de la estrategia de reintentos.
        if (db.Database.IsRelational() && db.Database.CurrentTransaction is null)
        {
            var strategy = db.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
                var done = await ApplyRolesAsync(invitationId, roleIds, updatedBy, cancellationToken);
                if (done)
                    await transaction.CommitAsync(cancellationToken);
                else
                    await transaction.RollbackAsync(cancellationToken);
                return done;
            });
        }

        return await ApplyRolesAsync(invitationId, roleIds, updatedBy, cancellationToken);
    }

    private async Task<bool> ApplyRolesAsync(
        Guid invitationId, IReadOnlyList<Guid> roleIds, Guid updatedBy, CancellationToken cancellationToken)
    {
        var invitation = await db.UserInvitations
            .FirstOrDefaultAsync(x => x.Id == invitationId, cancellationToken);

        // Estado comprobado dentro de la transacción: si otro proceso la aceptó o canceló, no se toca nada.
        if (invitation is null || invitation.Status != "pending")
            return false;

        var now = DateTimeOffset.UtcNow;
        var wanted = roleIds.Distinct().ToList();

        // Incluye las filas ya en soft-delete: el índice único (tenant, invitación, rol) no es parcial, así que un rol
        // que vuelve se REVIVE en vez de insertarse otra vez.
        var existing = await db.InvitationRoles
            .Where(r => r.InvitationId == invitationId)
            .ToListAsync(cancellationToken);

        // El índice uq_invitation_roles_single permite UNA sola fila activa por invitación: primero se
        // borran (y guardan) las que ya no se quieren; si no, EF puede mandar el INSERT/revive antes del UPDATE.
        foreach (var row in existing.Where(r => r.DeletedAt is null && !wanted.Contains(r.RoleId)))
        {
            row.DeletedAt = now;
            row.DeletedBy = updatedBy;
        }

        await db.SaveChangesAsync(cancellationToken);

        foreach (var row in existing.Where(r => r.DeletedAt is not null && wanted.Contains(r.RoleId)))
        {
            row.DeletedAt = null;
            row.DeletedBy = null;
            row.UpdatedAt = now;
            row.UpdatedBy = updatedBy;
        }

        foreach (var roleId in wanted.Where(w => existing.TrueForAll(e => e.RoleId != w)))
        {
            db.InvitationRoles.Add(new InvitationRole
            {
                Id = Guid.CreateVersion7(),
                TenantId = invitation.TenantId,
                InvitationId = invitationId,
                RoleId = roleId,
                CreatedAt = now,
                RowVersion = 0,
            });
        }

        invitation.RoleId = wanted[0];
        invitation.UpdatedAt = now;
        invitation.UpdatedBy = updatedBy;

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
