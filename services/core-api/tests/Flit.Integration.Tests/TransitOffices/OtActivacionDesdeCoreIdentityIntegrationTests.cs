using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Security;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Integration.Tests.Postgres;
using Flit.Integration.Tests.Tenancy;
using Flit.Modules.Security.Domain.Auth;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Integration.Tests.TransitOffices;

/// <summary>
/// Bug #15054: <c>POST /api/v1/auth/activate</c> lo atiende core-identity, cuyo contexto es <see cref="IdentityDbContext"/>
/// (no <c>FlitDbContext</c>). La activación con ese contexto debe escribir el alcance del invitado OT en el mismo SaveChanges
/// que el alta del usuario; antes el hook solo existía en core-api y el invitado quedaba sin fila = «Todos».
/// </summary>
public sealed class OtActivacionDesdeCoreIdentityIntegrationTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly Guid Inviter = HierarchyScenario.UserOf(HierarchyScenario.C1);

    private IdentityDbContext NewIdentityContext()
    {
        var options = new DbContextOptionsBuilder<IdentityDbContext>();
        NpgsqlConventions.Apply(options, Fixture.ConnectionString);
        return new IdentityDbContext(options.Options);
    }

    private async Task<Guid> SeedInvitationAsync(string email)
    {
        var id = Guid.NewGuid();
        await using var ctx = NewContext();
        ctx.UserInvitations.Add(new UserInvitation
        {
            Id = id, TenantId = HierarchyScenario.O, Email = email, FullName = "Invitado", TokenHash = "h",
            InvitedBy = Inviter, CreatedAt = DateTimeOffset.UtcNow,
        });
        await ctx.SaveChangesAsync(Ct);
        return id;
    }

    private async Task ActivateAsync(Guid invitationId, string email)
    {
        await using var ctx = NewIdentityContext();
        var repo = new UserActivationRepository(ctx, [new OtInvitationClientScopeActivationHook(ctx)]);
        await repo.ActivateAsync(
            new ActivationData(invitationId, email, "Invitado", "hash", HierarchyScenario.O, [], Inviter, DateTimeOffset.UtcNow),
            Ct);
    }

    [PostgresFact]
    public async Task Activar_ConCompaniasEnLaInvitacion_EscribeEspecificosConEsasCompanias()
    {
        await HierarchyScenario.SeedAsync(Fixture);
        const string email = "ci-especificos@it.local";
        var invitation = await SeedInvitationAsync(email);
        await using (var ctx = NewContext())
        {
            ctx.OtInvitationClientScopeClients.AddRange(
                new OtInvitationClientScopeClientEntity { InvitationId = invitation, ClientTenantId = HierarchyScenario.C1 },
                new OtInvitationClientScopeClientEntity { InvitationId = invitation, ClientTenantId = HierarchyScenario.C2 });
            await ctx.SaveChangesAsync(Ct);
        }

        await ActivateAsync(invitation, email);

        await using var verify = NewContext();
        var user = await verify.Users.AsNoTracking().SingleAsync(u => u.Email == email, Ct);
        var scope = await verify.OtUserClientScopes.AsNoTracking().Include(s => s.Clients).SingleAsync(s => s.UserId == user.Id, Ct);
        scope.Mode.Should().Be(OtUserClientScopeModes.Especificos);
        scope.TransitOfficeId.Should().Be(HierarchyScenario.Ot1);
        scope.Clients.Select(c => c.ClientTenantId).Should().BeEquivalentTo([HierarchyScenario.C1, HierarchyScenario.C2]);

        // Lo lee el resolver de core-api con la misma regla: restringido a esas compañías, no «sin restricción».
        var restriction = await OtUserClientScopeReader.ReadAsync(verify, user.Id, HierarchyScenario.Ot1, Ct);
        restriction.Should().NotBeNull();
        restriction!.Ids.Should().BeEquivalentTo([HierarchyScenario.C1, HierarchyScenario.C2]);
    }

    [PostgresFact]
    public async Task Activar_ConCabeceraExceptoReservados_EscribeEseModoSinCompanias()
    {
        await HierarchyScenario.SeedAsync(Fixture);
        const string email = "ci-excepto@it.local";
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

        await using var verify = NewContext();
        var user = await verify.Users.AsNoTracking().SingleAsync(u => u.Email == email, Ct);
        var scope = await verify.OtUserClientScopes.AsNoTracking().Include(s => s.Clients).SingleAsync(s => s.UserId == user.Id, Ct);
        scope.Mode.Should().Be(OtUserClientScopeModes.ExceptoReservados);
        scope.Clients.Should().BeEmpty();
    }

    [PostgresFact]
    public async Task Activar_SinAlcanceEnLaInvitacion_EscribeTodosExplicito()
    {
        await HierarchyScenario.SeedAsync(Fixture);
        const string email = "ci-todos@it.local";
        var invitation = await SeedInvitationAsync(email);

        await ActivateAsync(invitation, email);

        await using var verify = NewContext();
        var user = await verify.Users.AsNoTracking().SingleAsync(u => u.Email == email, Ct);
        (await verify.OtUserClientScopes.AsNoTracking().SingleAsync(s => s.UserId == user.Id, Ct)).Mode
            .Should().Be(OtUserClientScopeModes.Todos);
    }
}
