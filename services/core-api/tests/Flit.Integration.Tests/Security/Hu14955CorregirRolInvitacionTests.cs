using Flit.Infrastructure.Persistence.Entities.Security;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Integration.Tests.Postgres;
using Flit.Modules.Security.Domain.Auth;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Integration.Tests.Security;

/// <summary>
/// HU #14955 (Épica #14914) — contra PostgreSQL real: corregir el rol de una invitación pendiente varias veces
/// no choca con el índice uq_invitation_roles_single (una sola fila activa por invitación).
/// <para>
/// Uso de ejemplo: con la invitación en el rol A, <c>ReplaceRolesAsync(id, [B])</c> y luego <c>[C]</c> o de nuevo <c>[A]</c>
/// deja exactamente una fila activa.
/// </para>
/// </summary>
public sealed class Hu14955CorregirRolInvitacionTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private static readonly Guid Tenant = TenantSeed.ParentId;
    private static readonly Guid Invitador = Guid.Parse("0199a000-0000-7000-8000-000000014955");
    private static readonly Guid RolA = Guid.Parse("0199a000-0000-7000-8000-0000000149a1");
    private static readonly Guid RolB = Guid.Parse("0199a000-0000-7000-8000-0000000149b2");
    private static readonly Guid RolC = Guid.Parse("0199a000-0000-7000-8000-0000000149c3");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        if (!PostgresAvailability.IsAvailable)
            return;

        await using var ctx = NewContext();
        ctx.Tenants.Add(TenantSeed.GroupParent());
        ctx.Users.Add(new User
        {
            Id = Invitador,
            Email = "invitador-14955@example.test",
            DisplayName = "Invitador",
            Status = "active",
            HomeTenantId = Tenant,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        foreach (var (id, code) in new[] { (RolA, "R14955A"), (RolB, "R14955B"), (RolC, "R14955C") })
        {
            ctx.Roles.Add(new Role
            {
                Id = id, Code = code, Name = code, TargetEntityType = "COMPANY", ProductCode = "tramites",
                IsActive = true, CreatedAt = DateTimeOffset.UtcNow,
            });
        }
        await ctx.SaveChangesAsync(Ct);
    }

    private async Task<Guid> CrearAsync()
    {
        await using var db = NewContext();
        return await new InvitationRepository(db).CreateAsync(
            new UserInvitationData(Tenant, "rol-14955@example.test", "Rol", [RolA], Guid.NewGuid().ToString("N"), Invitador), Ct);
    }

    private async Task CambiarAsync(Guid id, Guid rol)
    {
        await using var db = NewContext();
        (await new InvitationRepository(db).ReplaceRolesAsync(id, [rol], Invitador, Ct)).Should().BeTrue();
    }

    private async Task<List<Guid>> ActivosAsync(Guid id)
    {
        await using var db = NewContext();
        return await db.InvitationRoles.Where(r => r.InvitationId == id && r.DeletedAt == null)
            .Select(r => r.RoleId).ToListAsync(Ct);
    }

    [PostgresFact]
    public async Task Corregir_el_rol_dos_veces_A_B_C_deja_una_sola_fila_activa()
    {
        var id = await CrearAsync();

        await CambiarAsync(id, RolB);
        await CambiarAsync(id, RolC);

        (await ActivosAsync(id)).Should().Equal(RolC);
    }

    [PostgresFact]
    public async Task Volver_a_un_rol_anterior_A_B_A_revive_la_fila_sin_chocar()
    {
        var id = await CrearAsync();

        await CambiarAsync(id, RolB);
        await CambiarAsync(id, RolA);

        (await ActivosAsync(id)).Should().Equal(RolA);
    }
}
