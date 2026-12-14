using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Integration.Tests.Postgres;
using Flit.Integration.Tests.Tenancy;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Flit.Integration.Tests.TransitOffices;

/// <summary>HU #14963 (A2) contra PostgreSQL real: cálculo de reservados (AC1/AC3/AC4/AC6) y plan con el índice parcial (AC12).</summary>
public sealed class OtClientReservationsIntegrationTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task AddScopeAsync(Guid user, string mode, params Guid[] clients)
    {
        await using var ctx = NewContext();
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        ctx.OtUserClientScopes.Add(new OtUserClientScopeEntity
        {
            Id = id, TenantId = HierarchyScenario.O, UserId = user, TransitOfficeId = HierarchyScenario.Ot1, Mode = mode,
            CreatedAt = now, UpdatedAt = now,
            Clients = [.. clients.Select(c => new OtUserClientScopeClientEntity { ScopeId = id, ClientTenantId = c, CreatedAt = now })],
        });
        await ctx.SaveChangesAsync(Ct);
    }

    [PostgresFact]
    public async Task Reservados_ExcluyenInactivosYEliminados_YElModoNuevoNoSeLeeComoSinRestriccion()
    {
        await HierarchyScenario.SeedAsync(Fixture);
        var u1 = HierarchyScenario.UserOf(HierarchyScenario.C1);
        var u2 = HierarchyScenario.UserOf(HierarchyScenario.C2);
        await AddScopeAsync(u1, OtUserClientScopeModes.ExceptoReservados);
        await AddScopeAsync(u2, OtUserClientScopeModes.Especificos, HierarchyScenario.C1);

        await using (var ctx = NewContext())
        {
            var r = await OtUserClientScopeReader.ReadAsync(ctx, u1, HierarchyScenario.Ot1, Ct);
            r.Should().NotBeNull();
            r!.Kind.Should().Be(OtClientRestrictionKind.ExceptReserved);
            r.Ids.Should().BeEquivalentTo([HierarchyScenario.C1]);
        }

        await using (var ctx = NewContext())
        {
            await ctx.Database.ExecuteSqlInterpolatedAsync($"UPDATE identity.users SET status = 'inactive' WHERE id = {u2}", Ct);
            (await OtUserClientScopeReader.ReadAsync(ctx, u1, HierarchyScenario.Ot1, Ct))!.Ids.Should().BeEmpty("desactivar libera");
            await ctx.Database.ExecuteSqlInterpolatedAsync($"UPDATE identity.users SET status = 'active', deleted_at = now() WHERE id = {u2}", Ct);
            (await OtUserClientScopeReader.ReadAsync(ctx, u1, HierarchyScenario.Ot1, Ct))!.Ids.Should().BeEmpty("eliminar libera");
        }
    }

    [PostgresFact]
    public async Task Reservados_Plan_UsaElIndiceParcialDeA1()
    {
        await HierarchyScenario.SeedAsync(Fixture);
        await AddScopeAsync(HierarchyScenario.UserOf(HierarchyScenario.C2), OtUserClientScopeModes.Especificos, HierarchyScenario.C1);

        await using var cn = await Fixture.OpenConnectionAsync();
        await using (var off = new NpgsqlCommand("SET enable_seqscan = off", cn))
        {
            await off.ExecuteNonQueryAsync(Ct);
        }

        await using var cmd = new NpgsqlCommand(
            "EXPLAIN SELECT DISTINCT c.client_tenant_id FROM admin.ot_user_client_scopes s " +
            "JOIN admin.ot_user_client_scope_clients c ON c.scope_id = s.id " +
            "JOIN identity.users u ON u.id = s.user_id " +
            "WHERE s.transit_office_id = @o AND s.mode = 'especificos' AND u.deleted_at IS NULL AND u.status = 'active' AND s.user_id <> @self",
            cn);
        cmd.Parameters.AddWithValue("o", HierarchyScenario.Ot1);
        cmd.Parameters.AddWithValue("self", Guid.NewGuid());
        var plan = new System.Text.StringBuilder();
        await using (var reader = await cmd.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                plan.AppendLine(reader.GetString(0));
            }
        }

        plan.ToString().Should().Contain("ix_ot_user_client_scopes_office_especificos");
    }
}
