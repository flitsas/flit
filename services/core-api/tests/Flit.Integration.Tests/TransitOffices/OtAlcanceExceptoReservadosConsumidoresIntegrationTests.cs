using System.Security.Claims;
using Flit.Admin.Application.Companies.MandateSigners.CreateMandateSigner;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Admin.Domain.OtQueries;
using Flit.Api.UseCases.RevocationRequests;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Integration.Tests.Postgres;
using Flit.Integration.Tests.Tenancy;
using Flit.Modules.Quipux.Domain.Envios;
using Flit.Tramites.Domain.RevocationRequests;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Integration.Tests.TransitOffices;

/// <summary>
/// HU #14964 (A3, AC9) contra PostgreSQL real: un cliente reservado por otro usuario no aparece en bandeja, contadores,
/// filtro Empresa, Quipux, revocatorias ni mandatarios para quien tiene «Todos excepto reservados». U2 (específicos: C1)
/// reserva a C1; U1 (excepto_reservados) debe ver a todos menos a C1.
/// </summary>
public sealed class OtAlcanceExceptoReservadosConsumidoresIntegrationTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly Guid U1 = HierarchyScenario.UserOf(HierarchyScenario.C2);
    private static readonly Guid U2 = HierarchyScenario.UserOf(HierarchyScenario.X);

    private async Task SeedAsync()
    {
        await HierarchyScenario.SeedAsync(Fixture);
        await using var ctx = NewContext();
        var now = DateTimeOffset.UtcNow;
        var idU2 = Guid.NewGuid();
        ctx.OtUserClientScopes.AddRange(
            new OtUserClientScopeEntity
            {
                Id = Guid.NewGuid(), TenantId = HierarchyScenario.O, UserId = U1, TransitOfficeId = HierarchyScenario.Ot1,
                Mode = OtUserClientScopeModes.ExceptoReservados, CreatedAt = now, UpdatedAt = now,
            },
            new OtUserClientScopeEntity
            {
                Id = idU2, TenantId = HierarchyScenario.O, UserId = U2, TransitOfficeId = HierarchyScenario.Ot1,
                Mode = OtUserClientScopeModes.Especificos, CreatedAt = now, UpdatedAt = now,
                Clients = [new OtUserClientScopeClientEntity { ScopeId = idU2, ClientTenantId = HierarchyScenario.C1, CreatedAt = now }],
            });
        await ctx.SaveChangesAsync(Ct);
    }

    private static HttpOtUserClientScopeResolver ResolverDeU1(Flit.Infrastructure.Persistence.FlitDbContext ctx) =>
        new(ctx, new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim("sub", U1.ToString()), new Claim(ClaimTypes.Role, "ot_gestor")], "test")),
            },
        });

    [PostgresFact]
    public async Task ClienteReservado_NoApareceEnBandeja_Contadores_FiltroEmpresaNiSalud()
    {
        await SeedAsync();
        await using var ctx = NewContext();
        var repo = new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher(), clientScope: ResolverDeU1(ctx));

        var page = await repo.ListAsync(HierarchyScenario.O, new OtClientProcedureFilter { Page = 1, PageSize = 100 }, cancellationToken: Ct);
        var counters = await repo.GetBandejaCountersAsync(HierarchyScenario.O, null, cancellationToken: Ct);
        var fields = await repo.GetBandejaFilterFieldsAsync(HierarchyScenario.O, cancellationToken: Ct);
        var health = await repo.GetDeliveryHealthAsync(HierarchyScenario.O, cancellationToken: Ct);

        page.Items.Select(i => i.ClientTenantId).Should().BeEquivalentTo(HierarchyScenario.Clients.Where(c => c != HierarchyScenario.C1));
        counters!.PorDecidir.Should().Be(HierarchyScenario.Clients.Count - 1);
        health!.DeliveredTotal.Should().Be(HierarchyScenario.Clients.Count - 1);
        fields!.Single(f => f.Id == OtBandejaQueryFieldCatalog.Empresa).Options!
            .Select(o => o.Value).Should().NotContain(HierarchyScenario.C1.ToString());
        // HU #14966 (A5): el detalle de un cliente reservado por otro ya no es 404 sino 403 OT_PROCEDURE_OUT_OF_SCOPE.
        var detalle = () => repo.GetByIdAsync(HierarchyScenario.O, HierarchyScenario.DeliveredProcedureOf(HierarchyScenario.C1), Ct);
        await detalle.Should().ThrowAsync<Flit.Admin.Domain.OtClientProcedures.OtProcedureOutOfClientScopeException>();
    }

    [PostgresFact]
    public async Task ClienteReservado_NoApareceEnQuipux()
    {
        await SeedAsync();
        await using (var seed = NewContext())
        {
            foreach (var tenant in new[] { HierarchyScenario.C1, HierarchyScenario.C2 })
            {
                seed.QuipuxSubmissions.Add(new QuipuxSubmission
                {
                    Id = Guid.NewGuid(), TenantId = tenant, ProcedureInstanceId = HierarchyScenario.DeliveredProcedureOf(tenant),
                    DocumentName = "FLIT_" + HierarchyScenario.CodeOf(tenant), AttachmentId = Guid.NewGuid(),
                    QuipuxProcedureType = 16, QuipuxRequirementType = 51, DivipoCode = "11001",
                    Status = QuipuxSubmissionEstado.Pendiente, CreatedAt = DateTimeOffset.UtcNow,
                });
            }

            await seed.SaveChangesAsync(Ct);
        }

        await using var ctx = NewContext();
        var repo = new DbQuipuxSubmissionConsoleRepository(ctx, ResolverDeU1(ctx));

        var page = await repo.ListByTransitOfficeAsync(HierarchyScenario.Ot1, 1, 50, Ct);

        page.Items.Select(i => i.ProcedureInstanceId).Should()
            .BeEquivalentTo([HierarchyScenario.DeliveredProcedureOf(HierarchyScenario.C2)]);
    }

    [PostgresFact]
    public async Task ClienteReservado_NoApareceEnRevocatorias()
    {
        await SeedAsync();
        await using (var seed = NewContext())
        {
            foreach (var tenant in new[] { HierarchyScenario.C1, HierarchyScenario.C2 })
            {
                seed.ProcedureRevocationRequests.Add(new ProcedureRevocationRequest
                {
                    Id = Guid.NewGuid(), TenantId = tenant, ProcedureInstanceId = HierarchyScenario.DeliveredProcedureOf(tenant),
                    AttemptNumber = 1, Status = ProcedureRevocationRequestStatus.Solicitada,
                    Reason = "El trámite se aprobó con datos incorrectos.", RequestedBy = HierarchyScenario.UserOf(tenant),
                    RequestedAt = DateTimeOffset.UtcNow,
                });
            }

            await seed.SaveChangesAsync(Ct);
        }

        await using var ctx = NewContext();
        var resolver = ResolverDeU1(ctx);
        var handler = new ListOtRevocationRequestsHandler(
            new OtClientProcedureRepository(ctx, new NullTramiteTransitionPublisher()),
            new ProcedureRevocationRequestRepository(ctx), resolver);

        var result = await handler.HandleAsync(
            new ListOtRevocationRequestsQuery(HierarchyScenario.O, null, null, null, null, null, null), Ct);

        result.Items.Select(i => i.ProcedureInstanceId).Should()
            .BeEquivalentTo([HierarchyScenario.DeliveredProcedureOf(HierarchyScenario.C2)]);
        result.Total.Should().Be(1);
    }

    [PostgresFact]
    public async Task ClienteReservado_NoSePuedeVincularAUnMandatario()
    {
        await SeedAsync();
        await using var ctx = NewContext();
        var handler = new CreateMandateSignerHandler(
            new DbTransitOfficeOperationalStatusReader(ctx), new DbMandateSignerReader(ctx), new MandateSignerRepository(ctx),
            clientScope: ResolverDeU1(ctx));

        var act = () => handler.HandleAsync(new CreateMandateSignerCommand
        {
            TransitOfficeId = HierarchyScenario.Ot1,
            FullName = "Ana Restrepo",
            DocumentNumber = "3000000001",
            CompanyTenantIds = [HierarchyScenario.C1],
            Email = "ana@flit.test",
            SignatureMethod = "biometria",
            CompanyVisibility = OtCompanyVisibility.DirectOrWithReceivedProcedures,
        }, Ct);

        await act.Should().ThrowAsync<OtClientScopeExceedsActorException>();
        (await ctx.MandateSigners.AsNoTracking().AnyAsync(s => s.DocumentNumber == "3000000001", Ct)).Should().BeFalse();
    }
}
