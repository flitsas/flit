using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Entities.Security;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Infrastructure.Persistence.Sql;
using Flit.Integration.Tests.Postgres;
using Flit.Integration.Tests.Tenancy;
using Flit.Modules.Security.Domain.Auth;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Npgsql;
using Xunit;

namespace Flit.Integration.Tests.TransitOffices;

/// <summary>HU #14962 (A1) contra PostgreSQL real: DDL 216 (modo nuevo, cabecera, backfill) y hook de activación.</summary>
public sealed class OtAlcanceExceptoReservadosIntegrationTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private const string Migration = "20261211120000_HU14962_OtAlcanceExceptoReservados";
    private const string Ddl = "216-HU14962-ot-alcance-modo-excepto-reservados.sql";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task ExecAsync(string sql)
    {
        await using var cn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(sql, cn);
        await cmd.ExecuteNonQueryAsync(Ct);
    }

    private async Task<long> CountAsync(string sql)
    {
        await using var cn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(sql, cn);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(Ct));
    }

    private async Task<Guid> SeedInvitationAsync(string email)
    {
        var id = Guid.NewGuid();
        await using var ctx = NewContext();
        ctx.UserInvitations.Add(new UserInvitation
        {
            Id = id, TenantId = HierarchyScenario.O, Email = email, FullName = "Invitado", TokenHash = "h",
            InvitedBy = HierarchyScenario.UserOf(HierarchyScenario.C1), CreatedAt = DateTimeOffset.UtcNow,
        });
        await ctx.SaveChangesAsync(Ct);
        return id;
    }

    private async Task ActivateAsync(Guid invitationId, string email)
    {
        await using var ctx = NewContext();
        var repo = new UserActivationRepository(ctx, [new OtInvitationClientScopeActivationHook(ctx)]);
        await repo.ActivateAsync(
            new ActivationData(invitationId, email, "Invitado", "hash", HierarchyScenario.O, [],
                HierarchyScenario.UserOf(HierarchyScenario.C1), DateTimeOffset.UtcNow),
            Ct);
    }

    [PostgresFact]
    public async Task Migracion_SeDescubreYEstaAplicada()
    {
        await using var ctx = NewContext();
        ctx.Database.GetMigrations().Should().Contain(Migration);
        (await ctx.Database.GetAppliedMigrationsAsync(Ct)).Should().Contain(Migration);
    }

    [PostgresFact]
    public async Task Ac1_Ac6_Check_AceptaModoNuevo_YRechazaOtrosEnAmbasTablas()
    {
        await HierarchyScenario.SeedAsync(Fixture);
        await using (var ctx = NewContext())
        {
            ctx.OtUserClientScopes.Add(new OtUserClientScopeEntity
            {
                Id = Guid.NewGuid(), TenantId = HierarchyScenario.O, UserId = HierarchyScenario.UserOf(HierarchyScenario.C1),
                TransitOfficeId = HierarchyScenario.Ot1, Mode = OtUserClientScopeModes.ExceptoReservados,
                CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
            });
            await ctx.SaveChangesAsync(Ct);
        }

        await using (var ctx = NewContext())
        {
            ctx.OtUserClientScopes.Add(new OtUserClientScopeEntity
            {
                Id = Guid.NewGuid(), TenantId = HierarchyScenario.O, UserId = HierarchyScenario.UserOf(HierarchyScenario.C2),
                TransitOfficeId = HierarchyScenario.Ot1, Mode = "otro",
                CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
            });
            await FluentActions.Awaiting(() => ctx.SaveChangesAsync(Ct)).Should().ThrowAsync<DbUpdateException>();
        }

        var invitation = await SeedInvitationAsync("cabecera@it.local");
        foreach (var mode in new[] { "todos", "especificos" })
        {
            await using var ctx = NewContext();
            ctx.OtInvitationClientScopes.Add(new OtInvitationClientScopeEntity { InvitationId = invitation, Mode = mode });
            await FluentActions.Awaiting(() => ctx.SaveChangesAsync(Ct)).Should().ThrowAsync<DbUpdateException>();
        }
    }

    [PostgresFact]
    public async Task Ac2_Ac3_Backfill_ExplicitaTodos_ConservaExistentes_EsIdempotente()
    {
        await HierarchyScenario.SeedAsync(Fixture);
        var sinFila = Guid.NewGuid();
        var conFila = Guid.NewGuid();
        await using (var ctx = NewContext())
        {
            foreach (var (id, email) in new[] { (sinFila, "bf-sin@it.local"), (conFila, "bf-con@it.local") })
            {
                ctx.Users.Add(new User
                {
                    Id = id, Email = email, DisplayName = "BF", Status = "active", HomeTenantId = HierarchyScenario.O,
                    CreatedAt = DateTimeOffset.UtcNow,
                });
            }

            await ctx.SaveChangesAsync(Ct);
            ctx.OtUserClientScopes.Add(new OtUserClientScopeEntity
            {
                Id = Guid.NewGuid(), TenantId = HierarchyScenario.O, UserId = conFila, TransitOfficeId = HierarchyScenario.Ot1,
                Mode = OtUserClientScopeModes.Especificos, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
                Clients = [new OtUserClientScopeClientEntity { ClientTenantId = HierarchyScenario.C1, CreatedAt = DateTimeOffset.UtcNow }],
            });
            await ctx.SaveChangesAsync(Ct);
        }

        await ExecAsync(EmbeddedDdl.LoadUp(Ddl));
        var tras1 = await CountAsync("SELECT count(*) FROM admin.ot_user_client_scopes");
        (await CountAsync($"SELECT count(*) FROM admin.ot_user_client_scopes WHERE user_id = '{sinFila}' AND mode = 'todos' AND transit_office_id = '{HierarchyScenario.Ot1}'"))
            .Should().Be(1);
        (await CountAsync($"SELECT count(*) FROM admin.ot_user_client_scopes WHERE user_id = '{conFila}' AND mode = 'especificos'")).Should().Be(1);
        (await CountAsync("SELECT count(*) FROM admin.ot_user_client_scope_clients")).Should().Be(1);

        // Segunda ejecución del DDL completo: sin duplicados ni errores.
        await ExecAsync(EmbeddedDdl.LoadUp(Ddl));
        (await CountAsync("SELECT count(*) FROM admin.ot_user_client_scopes")).Should().Be(tras1);
    }

    [PostgresFact]
    public async Task Ac4_Activacion_SinAlcanceEnLaInvitacion_EscribeTodosExplicito()
    {
        await HierarchyScenario.SeedAsync(Fixture);
        const string email = "ac4@it.local";
        var invitation = await SeedInvitationAsync(email);
        await ActivateAsync(invitation, email);

        await using var verify = NewContext();
        var user = await verify.Users.AsNoTracking().SingleAsync(u => u.Email == email, Ct);
        var scope = await verify.OtUserClientScopes.AsNoTracking().Include(s => s.Clients).SingleAsync(s => s.UserId == user.Id, Ct);
        scope.Mode.Should().Be(OtUserClientScopeModes.Todos);
        scope.TransitOfficeId.Should().Be(HierarchyScenario.Ot1);
        scope.Clients.Should().BeEmpty();
    }

    [PostgresFact]
    public async Task Ac5_Ac7_Activacion_HeredaModoDeLaCabecera_YLaCabeceraCaeEnCascada()
    {
        await HierarchyScenario.SeedAsync(Fixture);
        const string email = "ac5@it.local";
        var invitation = await SeedInvitationAsync(email);
        await using (var ctx = NewContext())
        {
            ctx.OtInvitationClientScopes.Add(new OtInvitationClientScopeEntity
            {
                InvitationId = invitation, Mode = OtUserClientScopeModes.ExceptoReservados,
            });
            await ctx.SaveChangesAsync(Ct);
        }

        await ActivateAsync(invitation, email);

        await using (var verify = NewContext())
        {
            var user = await verify.Users.AsNoTracking().SingleAsync(u => u.Email == email, Ct);
            var scope = await verify.OtUserClientScopes.AsNoTracking().Include(s => s.Clients).SingleAsync(s => s.UserId == user.Id, Ct);
            scope.Mode.Should().Be(OtUserClientScopeModes.ExceptoReservados);
            scope.Clients.Should().BeEmpty();
        }

        await ExecAsync($"DELETE FROM security.user_invitations WHERE id = '{invitation}'");
        (await CountAsync($"SELECT count(*) FROM admin.ot_invitation_client_scopes WHERE invitation_id = '{invitation}'")).Should().Be(0);
    }

    [PostgresFact]
    public async Task Lector_FallaCerrado_AnteExceptoReservados()
    {
        await HierarchyScenario.SeedAsync(Fixture);
        var user = HierarchyScenario.UserOf(HierarchyScenario.C1);
        await using (var ctx = NewContext())
        {
            ctx.OtUserClientScopes.Add(new OtUserClientScopeEntity
            {
                Id = Guid.NewGuid(), TenantId = HierarchyScenario.O, UserId = user, TransitOfficeId = HierarchyScenario.Ot1,
                Mode = OtUserClientScopeModes.ExceptoReservados, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
            });
            await ctx.SaveChangesAsync(Ct);
        }

        await using var read = NewContext();
        var resolver = new HttpOtUserClientScopeResolver(read, new Microsoft.AspNetCore.Http.HttpContextAccessor());
        var restriction = await resolver.GetRestrictionForUserAsync(user, HierarchyScenario.Ot1, Ct);
        restriction.Should().NotBeNull("excepto_reservados jamás se lee como «sin restricción»");
        restriction!.Kind.Should().Be(Flit.Admin.Domain.Companies.TransitOffices.OtClientRestrictionKind.ExceptReserved);
        restriction.Ids.Should().BeEmpty("nadie más reserva clientes");
    }
}
