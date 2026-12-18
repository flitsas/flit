using System.Security.Claims;
using Flit.Admin.Application.OtClientScopes;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Api.UseCases.RevocationRequests;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Catalogs;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Modules.Security.Domain.Auth;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.RevocationRequests;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Admin.Tests.OtClientProcedures;

/// <summary>
/// Alcance de compañías cliente por usuario del OT (mejora sin HU). Fija tres cosas: el DEFAULT (<c>todos</c> /
/// ausencia de fila) no cambia nada; el modo <c>especificos</c> recorta TODA superficie que pasa por los puntos
/// centrales (bandeja, contadores, detalle, acciones, métricas, revocatorias); y el mantenimiento del alcance
/// (reglas del caso de uso, auditoría, invitaciones).
///
/// <para>Uso de ejemplo del resolver: <c>new FakeScope([ClientA])</c> restringe al usuario a la compañía A;
/// <c>new FakeScope(null)</c> es «todos».</para>
/// </summary>
public sealed partial class OtUserClientScopeTests
{
    private static readonly Guid OtTenant = Guid.Parse("a0a0a0a0-0000-4000-8000-000000000001");
    private static readonly Guid ClientA = Guid.Parse("a0a0a0a0-0000-4000-8000-0000000000a1");
    private static readonly Guid ClientB = Guid.Parse("a0a0a0a0-0000-4000-8000-0000000000b2");
    private static readonly Guid Office = Guid.Parse("a0a0a0a0-0000-4000-8000-0000000000e1");
    private static readonly Guid ProcType = Guid.Parse("a0a0a0a0-0000-4000-8000-0000000000f1");
    private static readonly Guid ProcA = Guid.Parse("a0a0a0a0-0000-4000-8000-00000000aa01");
    private static readonly Guid ProcB = Guid.Parse("a0a0a0a0-0000-4000-8000-00000000bb02");
    private static readonly Guid UserX = Guid.Parse("a0a0a0a0-0000-4000-8000-0000000000c1");
    private static readonly Guid AdminUser = Guid.Parse("a0a0a0a0-0000-4000-8000-0000000000d1");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class FakeScope(IReadOnlyList<Guid>? restriction) : IOtUserClientScopeResolver
    {
        public Task<Flit.Admin.Domain.Companies.TransitOffices.OtClientRestriction?> GetRestrictionForUserAsync(Guid userId, Guid transitOfficeId, CancellationToken cancellationToken = default) =>
            Task.FromResult<Flit.Admin.Domain.Companies.TransitOffices.OtClientRestriction?>(restriction is null ? null : Flit.Admin.Domain.Companies.TransitOffices.OtClientRestriction.Specific(restriction));

        public Task<Flit.Admin.Domain.Companies.TransitOffices.OtClientRestriction?> GetRestrictionAsync(Guid transitOfficeId, CancellationToken cancellationToken = default) =>
            Task.FromResult<Flit.Admin.Domain.Companies.TransitOffices.OtClientRestriction?>(restriction is null ? null : Flit.Admin.Domain.Companies.TransitOffices.OtClientRestriction.Specific(restriction));
    }

    private sealed class MutableScope(IReadOnlyList<Guid>? initial) : IOtUserClientScopeResolver
    {
        public IReadOnlyList<Guid>? Restriction { get; set; } = initial;

        public Task<Flit.Admin.Domain.Companies.TransitOffices.OtClientRestriction?> GetRestrictionAsync(Guid transitOfficeId, CancellationToken cancellationToken = default) =>
            Task.FromResult<Flit.Admin.Domain.Companies.TransitOffices.OtClientRestriction?>(Restriction is null ? null : Flit.Admin.Domain.Companies.TransitOffices.OtClientRestriction.Specific(Restriction));

        public Task<Flit.Admin.Domain.Companies.TransitOffices.OtClientRestriction?> GetRestrictionForUserAsync(Guid userId, Guid transitOfficeId, CancellationToken cancellationToken = default) =>
            Task.FromResult<Flit.Admin.Domain.Companies.TransitOffices.OtClientRestriction?>(Restriction is null ? null : Flit.Admin.Domain.Companies.TransitOffices.OtClientRestriction.Specific(Restriction));
    }

    // ── Default: todos no cambia nada ───────────────────────────────────────────────

    [Theory]
    [InlineData(false)] // sin resolver (tests / procesos sin usuario)
    [InlineData(true)] // resolver que devuelve null = todos
    public async Task Todos_VeAmbasCompanias_EnListaYContadores(bool conResolver)
    {
        var db = SeedDb();
        await using var ctx = NewContext(db);
        var repo = Repo(ctx, conResolver ? new FakeScope(null) : null);

        var page = await repo.ListAsync(OtTenant, new OtClientProcedureFilter(), cancellationToken: Ct);
        var counters = await repo.GetBandejaCountersAsync(OtTenant, null, cancellationToken: Ct);

        page.Items.Select(i => i.Id).Should().BeEquivalentTo([ProcA, ProcB]);
        counters!.PorDecidir.Should().Be(2);
    }

    // ── Específicos: recorta la bandeja y todo lo que cuelga de ella ────────────────

    [Fact]
    public async Task Especificos_ListaYContadoresSoloVenLasAsignadas()
    {
        var db = SeedDb();
        await using var ctx = NewContext(db);
        var repo = Repo(ctx, new FakeScope([ClientA]));

        var page = await repo.ListAsync(OtTenant, new OtClientProcedureFilter(), cancellationToken: Ct);
        var counters = await repo.GetBandejaCountersAsync(OtTenant, null, cancellationToken: Ct);
        var health = await repo.GetDeliveryHealthAsync(OtTenant, cancellationToken: Ct);

        page.Items.Select(i => i.Id).Should().BeEquivalentTo([ProcA]);
        page.TotalCount.Should().Be(1);
        counters!.PorDecidir.Should().Be(1);
        health!.DeliveredTotal.Should().Be(1);
    }

    [Fact]
    public async Task Especificos_CamposDeFiltroNoOfreceLaEmpresaNoAsignada()
    {
        var db = SeedDb();
        await using var ctx = NewContext(db);

        var fields = await Repo(ctx, new FakeScope([ClientA]))
            .GetBandejaFilterFieldsAsync(OtTenant, cancellationToken: Ct);

        var empresas = fields!.Single(f => f.Id == Flit.Admin.Domain.OtQueries.OtBandejaQueryFieldCatalog.Empresa).Options!;
        empresas.Select(o => o.Value).Should().BeEquivalentTo([ClientA.ToString()]);
    }

    /// <summary>HU #14966 (A5): un trámite existente de un cliente fuera de alcance lanza 403 (antes: null/404).</summary>
    private static async Task FueraDeAlcanceAsync(Func<Task> accion) =>
        await accion.Should().ThrowAsync<Flit.Admin.Domain.OtClientProcedures.OtProcedureOutOfClientScopeException>();

    [Fact]
    public async Task Especificos_ElDetalleDeUnaCompaniaNoAsignadaEsInexistente()
    {
        var db = SeedDb();
        await using var ctx = NewContext(db);
        var repo = Repo(ctx, new FakeScope([ClientA]));

        await FueraDeAlcanceAsync(() => repo.GetByIdAsync(OtTenant, ProcB, Ct)); // A5: 403 OT_PROCEDURE_OUT_OF_SCOPE (antes 404)
        (await repo.GetByIdAsync(OtTenant, ProcA, Ct)).Should().NotBeNull();
    }

    [Fact]
    public async Task Especificos_NoSePuedeAprobarNiRechazarUnTramiteDeUnaCompaniaNoAsignada()
    {
        var db = SeedDb();
        await using (var ctx = NewContext(db))
        {
            var repo = Repo(ctx, new FakeScope([ClientA]));

            await FueraDeAlcanceAsync(() => repo.ApproveAsync(OtTenant, ProcB, AdminUser, OtTransitionSource.OtAdmin, cancellationToken: Ct));
            await FueraDeAlcanceAsync(() => repo.RejectAsync(OtTenant, ProcB, "motivo", AdminUser, OtTransitionSource.OtAdmin, cancellationToken: Ct));
        }

        await using var verify = NewContext(db);
        (await verify.ProcedureInstances.AsNoTracking().SingleAsync(p => p.Id == ProcB, Ct))
            .Status.Should().Be(TramiteEstado.Entregado, "el trámite ajeno no se tocó");
    }

    [Fact]
    public async Task QuitarUnClienteSurteEfectoDeInmediato_AunqueGestionaraSusTramites()
    {
        var db = SeedDb();

        await using (var ctx = NewContext(db))
        {
            (await Repo(ctx, new FakeScope([ClientA, ClientB])).GetByIdAsync(OtTenant, ProcB, Ct)).Should().NotBeNull();
        }

        // Mismo usuario, la siguiente petición: ya sin la compañía B.
        await using var after = NewContext(db);
        await FueraDeAlcanceAsync(() => Repo(after, new FakeScope([ClientA])).GetByIdAsync(OtTenant, ProcB, Ct));
    }

    [Fact]
    public async Task ResolverPorUsuarioExplicito_FuncionaSinHttpContext_ElDePeticionNoRestringe()
    {
        var db = SeedDb(scopeFor: UserX, scopeClients: [ClientA]);
        await using var ctx = NewContext(db);
        var resolver = Resolver(ctx, null); // job en segundo plano: sin HttpContext

        (await resolver.GetRestrictionAsync(Office, Ct)).Should().BeNull("sin usuario HTTP no hay a quién restringir");
        (await resolver.GetRestrictionForUserAsync(UserX, Office, Ct))!.Ids.Should().BeEquivalentTo([ClientA]);
        (await resolver.GetRestrictionForUserAsync(AdminUser, Office, Ct)).Should().BeNull("sin fila = todos");
    }

    [Fact]
    public async Task LaRestriccionSeReevaluaEnCadaOperacion_AunConLaMismaInstanciaDelRepositorio()
    {
        var db = SeedDb();
        await using var ctx = NewContext(db);
        var scope = new MutableScope([ClientA, ClientB]);
        var repo = Repo(ctx, scope);

        (await repo.GetByIdAsync(OtTenant, ProcB, Ct)).Should().NotBeNull();
        scope.Restriction = [ClientA];
        await FueraDeAlcanceAsync(() => repo.GetByIdAsync(OtTenant, ProcB, Ct)); // la restricción no queda pegada de la operación anterior
        scope.Restriction = null;
        (await repo.GetByIdAsync(OtTenant, ProcB, Ct)).Should().NotBeNull();
    }

    [Theory]
    [InlineData(true, false)] // alcance solo A: el titular (B) está fuera ⇒ mensaje genérico
    [InlineData(false, true)] // sin restricción ⇒ se informa el radicado
    public async Task PlacaEnUso_NoRevelaElRadicadoDeUnTramiteFueraDelAlcance(bool restringido, bool incluyeRadicado)
    {
        var db = SeedDb();
        await using (var seed = NewContext(db))
        {
            (await seed.ProcedureInstances.SingleAsync(p => p.Id == ProcB, Ct)).Plate = "ABC123";
            await seed.SaveChangesAsync(Ct);
        }

        await using var ctx = NewContext(db);
        var repo = new OtClientProcedureRepository(
            ctx, new NullTramiteTransitionPublisher(), new PlateRangeRepository(ctx),
            clientScope: new FakeScope(restringido ? [ClientA] : null));

        var result = await repo.AssignPlateAsync(OtTenant, ProcA, "ABC123", AdminUser, OtTransitionSource.OtAdmin, cancellationToken: Ct);

        result.Failure.Should().Be(PlateAssignmentFailure.PlateInUseByAnotherProcedure);
        if (incluyeRadicado)
            result.Detail.Should().Contain("R-B");
        else
            result.Detail.Should().NotContain("R-B").And.NotContain(TramiteEstado.Entregado);
    }

    [Fact]
    public async Task SeleccionPorLote_SoloResuelveLasAsignadas()
    {
        var db = SeedDb();
        await using var ctx = NewContext(db);
        var repo = Repo(ctx, new FakeScope([ClientA]));

        var porIds = await repo.ListAccessibleRefsAsync(OtTenant, null, [ProcA, ProcB], cancellationToken: Ct);
        var porFiltro = await repo.ListAccessibleRefsAsync(OtTenant, new OtClientProcedureFilter(), null, cancellationToken: Ct);
        var conteo = await repo.CountAccessibleRefsAsync(OtTenant, new OtClientProcedureFilter(), null, cancellationToken: Ct);

        porIds.Select(r => r.Id).Should().BeEquivalentTo([ProcA]);
        porFiltro.Select(r => r.Id).Should().BeEquivalentTo([ProcA]);
        conteo.Should().Be(1);
    }

    // ── Métricas / consultas: intersección con el convenio ──────────────────────────

    [Fact]
    public async Task Metricas_SoloContabilizanLasAsignadas()
    {
        var db = SeedDb(atrasados: true);

        await using (var todos = NewContext(db))
        {
            var snap = await new OtMetricsReadRepository(todos, null, new FakeScope(null))
                .GetAlertSnapshotAsync(OtTenant, windowMinutes: 1440, cancellationToken: Ct);
            snap!.StuckCount.Should().Be(2);
        }

        await using var restringido = NewContext(db);
        var soloA = await new OtMetricsReadRepository(restringido, null, new FakeScope([ClientA]))
            .GetAlertSnapshotAsync(OtTenant, windowMinutes: 1440, cancellationToken: Ct);
        soloA!.StuckCount.Should().Be(1);
    }

    [Fact]
    public async Task Metricas_UnaCompaniaAsignadaSinConvenioDejaDeVerse_Interseccion()
    {
        var db = SeedDb(atrasados: true);
        await using (var seed = NewContext(db))
        {
            var grantA = await seed.TenantTransitOfficeGrants.SingleAsync(g => g.TenantId == ClientA, Ct);
            grantA.IsEnabled = false;
            await seed.SaveChangesAsync(Ct);
        }

        await using var ctx = NewContext(db);
        var snap = await new OtMetricsReadRepository(ctx, null, new FakeScope([ClientA]))
            .GetAlertSnapshotAsync(OtTenant, windowMinutes: 1440, cancellationToken: Ct);

        snap!.StuckCount.Should().Be(0, "asignada pero sin convenio: la intersección la deja fuera");
    }

    // ── Revocatorias ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Revocatorias_SoloListaLasDeLasCompaniasAsignadas()
    {
        var db = SeedDb();
        await using (var seed = NewContext(db))
        {
            AddRevocation(seed, ProcA, ClientA);
            AddRevocation(seed, ProcB, ClientB);
            await seed.SaveChangesAsync(Ct);
        }

        await using var ctx = NewContext(db);
        var handler = new ListOtRevocationRequestsHandler(
            Repo(ctx, null), new ProcedureRevocationRequestRepository(ctx), new FakeScope([ClientA]));

        var result = await handler.HandleAsync(
            new ListOtRevocationRequestsQuery(OtTenant, null, null, null, null, null, null), Ct);

        result.Items.Should().ContainSingle().Which.ProcedureInstanceId.Should().Be(ProcA);
    }

    // ── Resolver (usuario del JWT) ──────────────────────────────────────────────────

    [Fact]
    public async Task Resolver_SuperAdminYProcesosSinUsuarioNoSeRestringen()
    {
        var db = SeedDb(scopeFor: UserX, scopeClients: [ClientA]);
        await using var ctx = NewContext(db);

        (await Resolver(ctx, null).GetRestrictionAsync(Office, Ct)).Should().BeNull("sin HTTP");
        (await Resolver(ctx, Principal(UserX, "SuperAdmin")).GetRestrictionAsync(Office, Ct)).Should().BeNull("Super Admin actúa sobre el OT");
    }

    [Fact]
    public async Task Resolver_UsuarioConFilaEspecificos_DevuelveSusCompanias_YElDemasTodos()
    {
        var db = SeedDb(scopeFor: UserX, scopeClients: [ClientA]);
        await using var ctx = NewContext(db);

        (await Resolver(ctx, Principal(UserX, "ot_gestor")).GetRestrictionAsync(Office, Ct))!.Ids.Should().BeEquivalentTo([ClientA]);
        (await Resolver(ctx, Principal(AdminUser, "ot_admin")).GetRestrictionAsync(Office, Ct)).Should().BeNull("sin fila = todos");
        (await Resolver(ctx, Principal(UserX, "ot_gestor")).GetRestrictionAsync(Guid.NewGuid(), Ct)).Should().BeNull("otro organismo");
    }

    [Fact]
    public async Task Resolver_AlcanceHuerfanoFallaCerrado_VeNada()
    {
        var db = SeedDb();
        await using (var seed = NewContext(db))
        {
            seed.OtUserClientScopes.Add(new OtUserClientScopeEntity
            {
                Id = Guid.NewGuid(), TenantId = OtTenant, UserId = UserX, TransitOfficeId = Office,
                Mode = OtUserClientScopeModes.Especificos, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
            });
            await seed.SaveChangesAsync(Ct);
        }

        await using var ctx = NewContext(db);
        var restriction = await Resolver(ctx, Principal(UserX, "ot_gestor")).GetRestrictionAsync(Office, Ct);
        restriction.Should().NotBeNull();
        restriction!.Ids.Should().BeEmpty();
        (await Repo(ctx, new FakeScope(restriction?.Ids)).ListAsync(OtTenant, new OtClientProcedureFilter(), cancellationToken: Ct))
            .Items.Should().BeEmpty();
    }

    // ── Mantenimiento: reglas del caso de uso ───────────────────────────────────────

    [Fact]
    public async Task Set_NadieCambiaSuPropioAlcance()
    {
        var db = SeedDb(usuarios: true);
        await using var ctx = NewContext(db);

        var status = await SetHandler(ctx).HandleAsync(
            new SetOtUserClientScopeCommand(OtTenant, null, UserX, UserX, OtClientScopeModes.Especificos, [ClientA]), Ct);

        status.Should().Be(SetOtUserClientScopeStatus.Self);
    }

    [Theory]
    [InlineData("especificos", 0, SetOtUserClientScopeStatus.Empty)]
    [InlineData("otro", 1, SetOtUserClientScopeStatus.InvalidMode)]
    public async Task Set_ValidaModoYMinimoUnaCompania(string mode, int cuantos, SetOtUserClientScopeStatus esperado)
    {
        var db = SeedDb(usuarios: true);
        await using var ctx = NewContext(db);

        var status = await SetHandler(ctx).HandleAsync(
            new SetOtUserClientScopeCommand(OtTenant, null, UserX, AdminUser, mode, cuantos == 0 ? [] : [ClientA]), Ct);

        status.Should().Be(esperado);
    }

    [Fact]
    public async Task Set_RechazaUnaCompaniaQueElOtNoVe_YUnUsuarioAjeno()
    {
        var db = SeedDb(usuarios: true);
        await using var ctx = NewContext(db);
        var handler = SetHandler(ctx);

        (await handler.HandleAsync(
            new SetOtUserClientScopeCommand(OtTenant, null, UserX, AdminUser, OtClientScopeModes.Especificos, [Guid.NewGuid()]), Ct))
            .Should().Be(SetOtUserClientScopeStatus.InvalidClient);
        (await handler.HandleAsync(
            new SetOtUserClientScopeCommand(OtTenant, null, Guid.NewGuid(), AdminUser, OtClientScopeModes.Todos, []), Ct))
            .Should().Be(SetOtUserClientScopeStatus.UserNotFound);
    }

    [Fact]
    public async Task Set_GuardaEspecificos_LeeElDetalle_AuditaYTodosEscribeFilaExplicita()
    {
        var db = SeedDb(usuarios: true);

        await using (var ctx = NewContext(db))
        {
            (await SetHandler(ctx).HandleAsync(
                new SetOtUserClientScopeCommand(OtTenant, null, UserX, AdminUser, OtClientScopeModes.Especificos, [ClientA]), Ct))
                .Should().Be(SetOtUserClientScopeStatus.Ok);
        }

        await using (var ctx = NewContext(db))
        {
            var repo = new OtUserClientScopeRepository(ctx);
            var view = await new GetOtUserClientScopeHandler(repo).HandleAsync(OtTenant, UserX, Ct);
            view!.Mode.Should().Be(OtClientScopeModes.Especificos);
            view.Clients.Select(c => c.TenantId).Should().BeEquivalentTo([ClientA]);
            (await repo.GetSummariesAsync(OtTenant, Ct))[UserX].ClientCount.Should().Be(1);

            var audit = await ctx.UserPermissionAudits.AsNoTracking().SingleAsync(Ct);
            audit.Action.Should().Be(OtUserClientScopeRepository.AuditAction);
            audit.ActorUserId.Should().Be(AdminUser);
            audit.TargetUserId.Should().Be(UserX);
            audit.TenantId.Should().Be(OtTenant);
            audit.ReasonCode.Should().Be("todos>especificos:1");
        }

        await using (var ctx = NewContext(db))
        {
            (await SetHandler(ctx).HandleAsync(
                new SetOtUserClientScopeCommand(OtTenant, null, UserX, AdminUser, OtClientScopeModes.Todos, [ClientB]), Ct))
                .Should().Be(SetOtUserClientScopeStatus.Ok);
        }

        await using var verify = NewContext(db);
        // HU #14965: 'todos' ya no borra la fila; queda explícito y sin lista.
        (await verify.OtUserClientScopes.Select(x => x.Mode).ToListAsync(Ct)).Should().Equal(OtUserClientScopeModes.Todos);
        (await verify.OtUserClientScopeClients.CountAsync(Ct)).Should().Be(0);
        (await verify.UserPermissionAudits.OrderBy(a => a.CreatedAt).Select(a => a.ReasonCode).ToListAsync(Ct))
            .Should().Equal("todos>especificos:1", "especificos>todos:0");
    }

    [Fact]
    public async Task Set_ReemplazaLaListaSinDuplicar()
    {
        var db = SeedDb(usuarios: true, scopeFor: UserX, scopeClients: [ClientA]);

        await using (var ctx = NewContext(db))
        {
            await SetHandler(ctx).HandleAsync(
                new SetOtUserClientScopeCommand(OtTenant, null, UserX, AdminUser, OtClientScopeModes.Especificos, [ClientB]), Ct);
        }

        await using var verify = NewContext(db);
        (await verify.OtUserClientScopeClients.Select(c => c.ClientTenantId).ToListAsync(Ct)).Should().BeEquivalentTo([ClientB]);
    }

    [Fact]
    public async Task ListaDeCompaniasCliente_SonLasVisiblesDelOt()
    {
        var db = SeedDb();
        await using var ctx = NewContext(db);

        var items = await new OtUserClientScopeRepository(ctx).ListClientCompaniesAsync(OtTenant, null, Ct);

        items.Select(i => i.TenantId).Should().BeEquivalentTo([ClientA, ClientB]);
        items.Single(i => i.TenantId == ClientA).Nit.Should().Be("900000001");
    }

    // ── Invitaciones ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Invitacion_ValidaElAlcanceYLoGuardaLigadoALaInvitacion()
    {
        var db = SeedDb();
        var invitationId = Guid.NewGuid();
        await using (var ctx = NewContext(db))
        {
            var validator = new ValidateOtInvitationClientScopeHandler(new OtUserClientScopeRepository(ctx));

            (await validator.HandleAsync(OtTenant, null, "especificos", [], Ct)).Status.Should().Be(SetOtUserClientScopeStatus.Empty);
            (await validator.HandleAsync(OtTenant, null, "especificos", [Guid.NewGuid()], Ct)).Status.Should().Be(SetOtUserClientScopeStatus.InvalidClient);
            (await validator.HandleAsync(OtTenant, null, "todos", [ClientA], Ct)).ClientTenantIds.Should().BeEmpty();

            var (status, ids) = await validator.HandleAsync(OtTenant, null, "especificos", [ClientA, ClientA], Ct);
            status.Should().Be(SetOtUserClientScopeStatus.Ok);
            ids.Should().BeEquivalentTo([ClientA]);

            ctx.UserInvitations.Add(new Flit.Infrastructure.Persistence.Entities.Security.UserInvitation
            {
                Id = invitationId, TenantId = OtTenant, Email = "x@x.test", FullName = "X", TokenHash = "h", InvitedBy = AdminUser,
            });
            await ctx.SaveChangesAsync(Ct);
            await new OtUserClientScopeRepository(ctx).SetInvitationScopeAsync(invitationId, ids, AdminUser, Ct);
        }

        await using var verify = NewContext(db);
        (await new OtUserClientScopeRepository(verify).GetInvitationSummariesAsync(OtTenant, Ct))[invitationId]
            .ClientCount.Should().Be(1);
    }

    [Fact]
    public async Task Activacion_MaterializaElAlcanceDeLaInvitacionParaElUsuarioNuevo()
    {
        var db = SeedDb();
        var invitationId = Guid.NewGuid();
        var newUser = Guid.NewGuid();
        await using (var seed = NewContext(db))
        {
            seed.OtInvitationClientScopeClients.Add(new OtInvitationClientScopeClientEntity
            {
                InvitationId = invitationId, ClientTenantId = ClientA, CreatedAt = DateTimeOffset.UtcNow,
            });
            await seed.SaveChangesAsync(Ct);
        }

        await using (var ctx = NewContext(db))
        {
            var data = new ActivationData(invitationId, "n@n.test", "N", "hash", OtTenant, [Guid.NewGuid()], AdminUser, DateTimeOffset.UtcNow);
            await new OtInvitationClientScopeActivationHook(ctx).OnUserCreatedAsync(data, newUser, Ct);
            await ctx.SaveChangesAsync(Ct);
        }

        await using var ctx2 = NewContext(db);
        var restriction = await Resolver(ctx2, Principal(newUser, "ot_gestor")).GetRestrictionAsync(Office, Ct);
        restriction!.Ids.Should().BeEquivalentTo([ClientA]);
    }

    [Fact]
    public async Task Activacion_SinAlcanceEnLaInvitacion_EscribeTodosExplicito()
    {
        var db = SeedDb();
        await using var ctx = NewContext(db);
        var data = new ActivationData(Guid.NewGuid(), "n@n.test", "N", "hash", OtTenant, [Guid.NewGuid()], AdminUser, DateTimeOffset.UtcNow);
        var newUser = Guid.NewGuid();

        await new OtInvitationClientScopeActivationHook(ctx).OnUserCreatedAsync(data, newUser, Ct);
        await ctx.SaveChangesAsync(Ct);

        // HU #14962 (A1): el alcance es explícito; sin alcance en la invitación queda 'todos' y sin compañías.
        var scope = await ctx.OtUserClientScopes.Include(s => s.Clients).SingleAsync(s => s.UserId == newUser, Ct);
        scope.Mode.Should().Be(OtUserClientScopeModes.Todos);
        scope.Clients.Should().BeEmpty();
    }

    // ── Un actor restringido no puede ampliar (política 1) ─────────────────────────────────────────

    [Theory]
    [InlineData(OtClientScopeModes.Todos, false)] // 'todos' amplía: prohibido
    [InlineData(OtClientScopeModes.Especificos, true)] // incluye ClientB, fuera de su alcance
    public async Task Set_ActorRestringido_NoPuedeAmpliar_403(string mode, bool incluyeClientB)
    {
        var db = SeedDb(usuarios: true, scopeFor: AdminUser, scopeClients: [ClientA]);
        await using (var ctx = NewContext(db))
        {
            var handler = new SetOtUserClientScopeHandler(new OtUserClientScopeRepository(ctx), new FakeScope([ClientA]));

            var status = await handler.HandleAsync(
                new SetOtUserClientScopeCommand(
                    OtTenant, null, UserX, AdminUser, mode, incluyeClientB ? [ClientA, ClientB] : []), Ct);

            status.Should().Be(SetOtUserClientScopeStatus.ExceedsActor);
        }

        await using var verify = NewContext(db);
        (await verify.OtUserClientScopes.CountAsync(s => s.UserId == UserX, Ct)).Should().Be(0, "no se guardó nada");
        (await verify.UserPermissionAudits.CountAsync(Ct)).Should().Be(0);
    }

    [Fact]
    public async Task Set_ActorRestringido_PuedeDarUnSubconjuntoDeSuAlcance()
    {
        var db = SeedDb(usuarios: true, scopeFor: AdminUser, scopeClients: [ClientA, ClientB]);
        await using (var ctx = NewContext(db))
        {
            var handler = new SetOtUserClientScopeHandler(new OtUserClientScopeRepository(ctx), new FakeScope([ClientA, ClientB]));

            (await handler.HandleAsync(
                new SetOtUserClientScopeCommand(OtTenant, null, UserX, AdminUser, OtClientScopeModes.Especificos, [ClientA]), Ct))
                .Should().Be(SetOtUserClientScopeStatus.Ok);
        }

        await using var verify = NewContext(db);
        var userXScope = await verify.OtUserClientScopes.AsNoTracking().SingleAsync(s => s.UserId == UserX, Ct);
        (await verify.OtUserClientScopeClients.Where(c => c.ScopeId == userXScope.Id).Select(c => c.ClientTenantId).ToListAsync(Ct))
            .Should().BeEquivalentTo([ClientA]);
    }

    [Fact]
    public async Task Set_ActorConAlcanceVacio_NoPuedeDarNada()
    {
        var db = SeedDb(usuarios: true);
        await using var ctx = NewContext(db);
        var handler = new SetOtUserClientScopeHandler(new OtUserClientScopeRepository(ctx), new FakeScope([]));

        (await handler.HandleAsync(
            new SetOtUserClientScopeCommand(OtTenant, null, UserX, AdminUser, OtClientScopeModes.Especificos, [ClientA]), Ct))
            .Should().Be(SetOtUserClientScopeStatus.ExceedsActor);
        (await handler.HandleAsync(
            new SetOtUserClientScopeCommand(OtTenant, null, UserX, AdminUser, OtClientScopeModes.Todos, []), Ct))
            .Should().Be(SetOtUserClientScopeStatus.ExceedsActor);
    }

    [Theory]
    [InlineData(false)] // sin resolver
    [InlineData(true)] // resolver sin restricción (Admin OT sin alcance / Super Admin)
    public async Task Set_ActorSinRestriccion_NadaCambia(bool conResolver)
    {
        var db = SeedDb(usuarios: true);
        await using var ctx = NewContext(db);
        var handler = new SetOtUserClientScopeHandler(
            new OtUserClientScopeRepository(ctx), conResolver ? new FakeScope(null) : null);

        (await handler.HandleAsync(
            new SetOtUserClientScopeCommand(OtTenant, null, UserX, AdminUser, OtClientScopeModes.Especificos, [ClientA, ClientB]), Ct))
            .Should().Be(SetOtUserClientScopeStatus.Ok);
        (await handler.HandleAsync(
            new SetOtUserClientScopeCommand(OtTenant, null, UserX, AdminUser, OtClientScopeModes.Todos, []), Ct))
            .Should().Be(SetOtUserClientScopeStatus.Ok);
    }

    // ── Invitación: el actor restringido no amplía y el invitado hereda su alcance (políticas 1 y 2) ───

    [Fact]
    public async Task Invitacion_ActorRestringido_NoPuedeDarTodosNiFueraDeSuAlcance()
    {
        var db = SeedDb(usuarios: true);
        await using var ctx = NewContext(db);
        var validator = new ValidateOtInvitationClientScopeHandler(new OtUserClientScopeRepository(ctx), new FakeScope([ClientA]));

        (await validator.HandleAsync(OtTenant, null, "todos", [], AdminUser, Ct)).Status
            .Should().Be(SetOtUserClientScopeStatus.ExceedsActor);
        (await validator.HandleAsync(OtTenant, null, "especificos", [ClientA, ClientB], AdminUser, Ct)).Status
            .Should().Be(SetOtUserClientScopeStatus.ExceedsActor);

        var (status, ids) = await validator.HandleAsync(OtTenant, null, "especificos", [ClientA], AdminUser, Ct);
        status.Should().Be(SetOtUserClientScopeStatus.Ok);
        ids.Should().BeEquivalentTo([ClientA]);
    }

    [Fact]
    public async Task Invitacion_ActorSinRestriccion_ConservaElComportamientoDeSiempre()
    {
        var db = SeedDb(usuarios: true);
        await using var ctx = NewContext(db);
        var validator = new ValidateOtInvitationClientScopeHandler(new OtUserClientScopeRepository(ctx), new FakeScope(null));

        (await validator.HandleAsync(OtTenant, null, "todos", [], AdminUser, Ct)).Status.Should().Be(SetOtUserClientScopeStatus.Ok);
        (await validator.HandleAsync(OtTenant, null, "especificos", [ClientA, ClientB], AdminUser, Ct)).Status
            .Should().Be(SetOtUserClientScopeStatus.Ok);
    }

    [Fact]
    public async Task Invitacion_SinClientScope_ElInvitadoHeredaExactamenteElAlcanceDelInvitador()
    {
        var db = SeedDb(usuarios: true);
        await using var ctx = NewContext(db);

        var restringido = await new ValidateOtInvitationClientScopeHandler(
                new OtUserClientScopeRepository(ctx), new FakeScope([ClientA, ClientA]))
            .InheritFromActorAsync(OtTenant, AdminUser, Ct);
        var libre = await new ValidateOtInvitationClientScopeHandler(
                new OtUserClientScopeRepository(ctx), new FakeScope(null))
            .InheritFromActorAsync(OtTenant, AdminUser, Ct);
        var huerfano = await new ValidateOtInvitationClientScopeHandler(
                new OtUserClientScopeRepository(ctx), new FakeScope([]))
            .InheritFromActorAsync(OtTenant, AdminUser, Ct);
        var sinResolver = await new ValidateOtInvitationClientScopeHandler(new OtUserClientScopeRepository(ctx))
            .InheritFromActorAsync(OtTenant, AdminUser, Ct);

        restringido.Restricted.Should().BeTrue();
        restringido.ClientTenantIds.Should().BeEquivalentTo([ClientA]);
        libre.Restricted.Should().BeFalse("el invitado queda en 'todos', como siempre");
        huerfano.Restricted.Should().BeTrue();
        huerfano.ClientTenantIds.Should().BeEmpty("alcance huérfano: el endpoint lo rechaza (fail-closed)");
        sinResolver.Restricted.Should().BeFalse();
    }

    [Fact]
    public async Task Activacion_InvitacionSinCompanias_DeUnInvitadorRestringido_HeredaSuAlcance()
    {
        var db = SeedDb(scopeFor: AdminUser, scopeClients: [ClientA]);
        var newUser = Guid.NewGuid();

        await using (var ctx = NewContext(db))
        {
            var data = new ActivationData(Guid.NewGuid(), "n@n.test", "N", "hash", OtTenant, [Guid.NewGuid()], AdminUser, DateTimeOffset.UtcNow);
            await new OtInvitationClientScopeActivationHook(ctx).OnUserCreatedAsync(data, newUser, Ct);
            await ctx.SaveChangesAsync(Ct);
        }

        await using var ctx2 = NewContext(db);
        (await Resolver(ctx2, Principal(newUser, "ot_gestor")).GetRestrictionAsync(Office, Ct))!.Ids
            .Should().BeEquivalentTo([ClientA], "nunca queda en 'todos' si quien lo invitó está restringido");
    }

    // ── Compañías elegibles: ya recortadas al alcance de quien llama (política 4) ───────────────────

    [Fact]
    public async Task CompaniasCliente_ActorRestringido_ItemsLimitadosYActorRestrictedTrue()
    {
        var db = SeedDb(usuarios: true);
        await using var ctx = NewContext(db);

        var result = await new ListOtClientCompaniesHandler(new OtUserClientScopeRepository(ctx), new FakeScope([ClientA]))
            .HandleAsync(OtTenant, null, AdminUser, Ct);

        result.ActorRestricted.Should().BeTrue();
        result.Items.Select(i => i.TenantId).Should().BeEquivalentTo([ClientA]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompaniasCliente_ActorSinRestriccion_TodasYActorRestrictedFalse(bool conResolver)
    {
        var db = SeedDb(usuarios: true);
        await using var ctx = NewContext(db);

        var result = await new ListOtClientCompaniesHandler(
                new OtUserClientScopeRepository(ctx), conResolver ? new FakeScope(null) : null)
            .HandleAsync(OtTenant, null, AdminUser, Ct);

        result.ActorRestricted.Should().BeFalse();
        result.Items.Select(i => i.TenantId).Should().BeEquivalentTo([ClientA, ClientB]);
    }

    // ── HU #14963 (A2): «Todos excepto reservados» ─────────────────────────────────────

    private static readonly Guid U1 = Guid.Parse("a0a0a0a0-0000-4000-8000-0000000000a9");
    private static readonly Guid U2 = Guid.Parse("a0a0a0a0-0000-4000-8000-0000000000b9");
    private static readonly Guid U3 = Guid.Parse("a0a0a0a0-0000-4000-8000-0000000000c9");

    /// <summary>U1 en excepto_reservados; U2 (y opcionalmente U3) en especificos con ClientA. Todos activos.</summary>
    private static async Task<string> SeedReservasAsync(bool u3Reserva = false, string u2Status = "active", bool u2Eliminado = false, string u1Mode = OtUserClientScopeModes.ExceptoReservados)
    {
        var db = SeedDb(usuarios: true);
        await using var ctx = NewContext(db);
        var now = DateTimeOffset.UtcNow;
        foreach (var (u, status, del) in new[] { (U1, "active", false), (U2, u2Status, u2Eliminado), (U3, "active", false) })
        {
            ctx.Users.Add(new User
            {
                Id = u, Email = $"{u}@ot.test", DisplayName = "U", Status = status, HomeTenantId = OtTenant, CreatedAt = now,
                DeletedAt = del ? now : null,
            });
        }

        void Scope(Guid user, string mode, params Guid[] clients)
        {
            var id = Guid.NewGuid();
            ctx.OtUserClientScopes.Add(new OtUserClientScopeEntity
            {
                Id = id, TenantId = OtTenant, UserId = user, TransitOfficeId = Office, Mode = mode, CreatedAt = now, UpdatedAt = now,
                Clients = [.. clients.Select(c => new OtUserClientScopeClientEntity { ScopeId = id, ClientTenantId = c, CreatedAt = now })],
            });
        }

        Scope(U1, u1Mode);
        Scope(U2, OtUserClientScopeModes.Especificos, ClientA);
        if (u3Reserva)
        {
            Scope(U3, OtUserClientScopeModes.Especificos, ClientA);
        }

        await ctx.SaveChangesAsync(Ct);
        return db;
    }

    private static async Task<OtClientRestriction?> RestriccionDeU1Async(string db)
    {
        await using var ctx = NewContext(db);
        return await Resolver(ctx, Principal(U1, "ot_gestor")).GetRestrictionAsync(Office, Ct);
    }

    [Fact] // AC1 + AC8
    public async Task ExceptoReservados_Resolver_DevuelveExceptReservedConLosClientesDeOtros_NuncaNull()
    {
        var r = await RestriccionDeU1Async(await SeedReservasAsync());

        r.Should().NotBeNull("excepto_reservados jamás es «sin restricción»");
        r!.Kind.Should().Be(OtClientRestrictionKind.ExceptReserved);
        r.Ids.Should().BeEquivalentTo([ClientA]);
        r.Allows(ClientB).Should().BeTrue();
        r.Allows(ClientA).Should().BeFalse();
    }

    [Fact] // AC1: bandeja, contadores y detalle de U1
    public async Task ExceptoReservados_Bandeja_NoMuestraElClienteReservado()
    {
        var db = await SeedReservasAsync();
        await using var ctx = NewContext(db);
        var repo = Repo(ctx, Resolver(ctx, Principal(U1, "ot_gestor")));

        var page = await repo.ListAsync(OtTenant, new OtClientProcedureFilter(), cancellationToken: Ct);
        var counters = await repo.GetBandejaCountersAsync(OtTenant, null, cancellationToken: Ct);
        var health = await repo.GetDeliveryHealthAsync(OtTenant, cancellationToken: Ct);

        page.Items.Select(i => i.Id).Should().BeEquivalentTo([ProcB]);
        counters!.PorDecidir.Should().Be(1);
        health!.DeliveredTotal.Should().Be(1);
        await FueraDeAlcanceAsync(() => repo.GetByIdAsync(OtTenant, ProcA, Ct));
    }

    [Fact] // AC2
    public async Task ExceptoReservados_ClienteNuevoQueNadieReservo_EntraSolo()
    {
        var db = await SeedReservasAsync();
        var nuevo = Guid.NewGuid();
        await using (var seed = NewContext(db))
        {
            seed.Tenants.Add(new Tenant { Id = nuevo, Code = "cli-n", LegalName = "Nuevo", TaxId = "900000009", TenantType = "client", CreatedAt = DateTimeOffset.UtcNow });
            await seed.SaveChangesAsync(Ct);
        }

        (await RestriccionDeU1Async(db))!.Allows(nuevo).Should().BeTrue();
    }

    [Fact] // AC3
    public async Task ExceptoReservados_VariosDesignados_SigueReservadoSiSeDesactivaUno()
    {
        var db = await SeedReservasAsync(u3Reserva: true);
        await using (var seed = NewContext(db))
        {
            (await seed.Users.SingleAsync(u => u.Id == U2, Ct)).Status = "inactive";
            await seed.SaveChangesAsync(Ct);
        }

        (await RestriccionDeU1Async(db))!.Allows(ClientA).Should().BeFalse("U3 sigue reservándolo");
    }

    [Theory] // AC4
    [InlineData("inactive", false)]
    [InlineData("active", true)] // eliminado (deleted_at)
    public async Task ExceptoReservados_Liberacion_AlDesactivarOEliminarAlUnicoDesignado(string status, bool eliminado)
    {
        var db = await SeedReservasAsync(u2Status: status, u2Eliminado: eliminado);

        var r = await RestriccionDeU1Async(db);

        r!.Ids.Should().BeEmpty();
        r.Allows(ClientA).Should().BeTrue("en la siguiente petición U1 ya lo ve");
    }

    [Fact] // AC5: la suspensión por producto no se consulta: el usuario sigue «active» en identity.users
    public async Task ExceptoReservados_UsuarioActivoSigueReservando_AunqueEsteSuspendidoPorProducto()
    {
        var db = await SeedReservasAsync();

        (await RestriccionDeU1Async(db))!.Ids.Should().BeEquivalentTo([ClientA]);
    }

    [Fact] // AC6: una invitación pendiente no tiene fila en ot_user_client_scopes, así que no reserva
    public async Task ExceptoReservados_InvitacionPendienteNoReserva()
    {
        var db = SeedDb(usuarios: true);
        await using (var seed = NewContext(db))
        {
            var now = DateTimeOffset.UtcNow;
            seed.Users.Add(new User { Id = U1, Email = "u1@ot.test", DisplayName = "U", Status = "active", HomeTenantId = OtTenant, CreatedAt = now });
            seed.OtUserClientScopes.Add(new OtUserClientScopeEntity
            {
                Id = Guid.NewGuid(), TenantId = OtTenant, UserId = U1, TransitOfficeId = Office,
                Mode = OtUserClientScopeModes.ExceptoReservados, CreatedAt = now, UpdatedAt = now,
            });
            await seed.SaveChangesAsync(Ct);
        }

        (await RestriccionDeU1Async(db))!.Ids.Should().BeEmpty();
    }

    [Fact] // AC7
    public async Task ExceptoReservados_TodoReservado_CeroTramitesYCifrasSinError_YNoEsSinRestriccion()
    {
        var db = await SeedReservasAsync();
        await using (var seed = NewContext(db))
        {
            var now = DateTimeOffset.UtcNow;
            var id = Guid.NewGuid();
            seed.OtUserClientScopes.Add(new OtUserClientScopeEntity
            {
                Id = id, TenantId = OtTenant, UserId = U3, TransitOfficeId = Office, Mode = OtUserClientScopeModes.Especificos, CreatedAt = now, UpdatedAt = now,
                Clients = [new OtUserClientScopeClientEntity { ScopeId = id, ClientTenantId = ClientB, CreatedAt = now }],
            });
            await seed.SaveChangesAsync(Ct);
        }

        await using var ctx = NewContext(db);
        var resolver = Resolver(ctx, Principal(U1, "ot_gestor"));
        var repo = Repo(ctx, resolver);

        (await resolver.GetRestrictionAsync(Office, Ct)).Should().NotBeNull();
        (await repo.ListAsync(OtTenant, new OtClientProcedureFilter(), cancellationToken: Ct)).Items.Should().BeEmpty();
        (await repo.GetBandejaCountersAsync(OtTenant, null, cancellationToken: Ct))!.PorDecidir.Should().Be(0);
        (await new OtMetricsReadRepository(ctx, null, resolver)
            .GetAlertSnapshotAsync(OtTenant, windowMinutes: 1440, cancellationToken: Ct))!.StuckCount.Should().Be(0);
    }

    [Fact] // AC8: modo desconocido => lista vacía (no ve nada), nunca null
    public async Task ModoDesconocido_FallaCerrado_NoVeNada()
    {
        var db = await SeedReservasAsync(u1Mode: "modo_futuro");

        var r = await RestriccionDeU1Async(db);

        r.Should().NotBeNull();
        r!.Kind.Should().Be(OtClientRestrictionKind.Specific);
        r.Ids.Should().BeEmpty();
    }

    [Fact] // AC9
    public async Task SinRestriccion_SuperAdminYJobs_ResuelvenNull()
    {
        var db = await SeedReservasAsync();
        await using var ctx = NewContext(db);

        (await Resolver(ctx, Principal(U1, "SuperAdmin")).GetRestrictionAsync(Office, Ct)).Should().BeNull();
        (await Resolver(ctx, null).GetRestrictionAsync(Office, Ct)).Should().BeNull();
    }

    [Fact] // AC10: el resolver no acopla el convenio; el histórico sin convenio y sin reservar sigue visible
    public async Task ExceptoReservados_HistoricoDeClienteSinConvenio_SigueVisibleEnBandeja()
    {
        var db = await SeedReservasAsync();
        await using (var seed = NewContext(db))
        {
            (await seed.TenantTransitOfficeGrants.SingleAsync(g => g.TenantId == ClientB, Ct)).IsEnabled = false;
            await seed.SaveChangesAsync(Ct);
        }

        await using var ctx = NewContext(db);
        var repo = Repo(ctx, Resolver(ctx, Principal(U1, "ot_gestor")));

        (await repo.GetByIdAsync(OtTenant, ProcB, Ct)).Should().NotBeNull();
        (await Resolver(ctx, Principal(U1, "ot_gestor")).GetRestrictionAsync(Office, Ct))!.Ids.Should().NotContain(ClientB);
    }

    [Fact] // AC13: métricas
    public async Task ExceptoReservados_Metricas_NoContabilizanElClienteReservado()
    {
        var db = SeedDb(atrasados: true);
        await using var ctx = NewContext(db);

        var snap = await new OtMetricsReadRepository(ctx, null, new FixedRestrictionResolver(OtClientRestriction.ExceptReserved([ClientA])))
            .GetAlertSnapshotAsync(OtTenant, windowMinutes: 1440, cancellationToken: Ct);

        snap!.StuckCount.Should().Be(1);
    }

    [Fact] // AC13: revocatorias (A3 completa el consumidor; aquí se prueba que no queda fail-open)
    public async Task ExceptoReservados_Revocatorias_NoListaLasDelClienteReservado()
    {
        var db = SeedDb();
        await using (var seed = NewContext(db))
        {
            AddRevocation(seed, ProcA, ClientA);
            AddRevocation(seed, ProcB, ClientB);
            await seed.SaveChangesAsync(Ct);
        }

        await using var ctx = NewContext(db);
        var handler = new ListOtRevocationRequestsHandler(
            Repo(ctx, null), new ProcedureRevocationRequestRepository(ctx),
            new FixedRestrictionResolver(OtClientRestriction.ExceptReserved([ClientA])));

        var result = await handler.HandleAsync(
            new ListOtRevocationRequestsQuery(OtTenant, null, null, null, null, null, null), Ct);

        result.Items.Should().ContainSingle().Which.ProcedureInstanceId.Should().Be(ProcB);
    }

    [Fact] // AC11/AC13: revalidación por ítem en segundo plano (ConsolidadoLoteAccessChecker) lee el modo nuevo
    public async Task ExceptoReservados_AccessCheckerDeLotes_RechazaElItemDelClienteReservado()
    {
        var db = await SeedReservasAsync();
        await using var ctx = NewContext(db);
        var checker = new Flit.Infrastructure.Security.ConsolidadoLoteAccessChecker(
            ctx, new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()));

        var delReservado = new Flit.Tramites.Application.UseCases.ConsolidadoLotes.LoteItemContexto(
            Guid.NewGuid(), Guid.NewGuid(), Flit.Tramites.Domain.Entities.ConsolidadoLotes.ConsolidadoExportOrigin.OtBandeja,
            OtTenant, ClientA, Office, U1, "ot_gestor", ProcA, "consolidado_maestro");

        (await checker.TieneAccesoAsync(delReservado, Ct)).Should().BeFalse();
    }

    // ── Soporte ─────────────────────────────────────────────────────────────────────

    private static OtClientProcedureRepository Repo(FlitDbContext ctx, IOtUserClientScopeResolver? scope) =>
        new(ctx, new NullTramiteTransitionPublisher(), clientScope: scope);

    private static SetOtUserClientScopeHandler SetHandler(FlitDbContext ctx) =>
        new(new OtUserClientScopeRepository(ctx));

    private static HttpOtUserClientScopeResolver Resolver(FlitDbContext ctx, ClaimsPrincipal? user) =>
        new(ctx, new HttpContextAccessor { HttpContext = user is null ? null : new DefaultHttpContext { User = user } });

    private static ClaimsPrincipal Principal(Guid userId, string role) =>
        new(new ClaimsIdentity(
            [new Claim("sub", userId.ToString()), new Claim(ClaimTypes.Role, role)],
            authenticationType: "test"));

    private static void AddRevocation(FlitDbContext ctx, Guid procedureId, Guid tenantId) =>
        ctx.ProcedureRevocationRequests.Add(new ProcedureRevocationRequest
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProcedureInstanceId = procedureId,
            AttemptNumber = 1,
            Status = ProcedureRevocationRequestStatus.Solicitada,
            Reason = "El trámite se aprobó con datos incorrectos.",
            RequestedBy = UserX,
            RequestedAt = DateTimeOffset.UtcNow,
        });

    /// <summary>OT con dos compañías cliente (A y B) con convenio y un trámite entregado de cada una.</summary>
    private static string SeedDb(
        bool atrasados = false,
        bool usuarios = false,
        Guid? scopeFor = null,
        Guid[]? scopeClients = null)
    {
        var db = Guid.NewGuid().ToString();
        using var ctx = NewContext(db);

        ctx.TransitOfficeProfiles.Add(new TransitOfficeProfile
        {
            Id = Guid.NewGuid(), TenantId = OtTenant, TransitOfficeId = Office, OperationMode = "dashboard", CreatedAt = DateTimeOffset.UtcNow,
        });
        ctx.ProcedureTypes.Add(new ProcedureType
        {
            Id = ProcType, Code = "matricula_inicial", Name = "Matrícula inicial", Family = "MATRICULAS", IsActive = true,
            PublicationStatus = PublicationStatus.Published, CreatedAt = DateTimeOffset.UtcNow,
        });

        foreach (var (id, code, nit, procId, reference) in new[]
                 {
                     (ClientA, "cli-a", "900000001", ProcA, "R-A"),
                     (ClientB, "cli-b", "900000002", ProcB, "R-B"),
                 })
        {
            ctx.Tenants.Add(new Tenant
            {
                Id = id, Code = code, LegalName = $"Compañía {code}", TaxId = nit, TenantType = "client", CreatedAt = DateTimeOffset.UtcNow,
            });
            ctx.TenantTransitOfficeGrants.Add(new TenantTransitOfficeGrant
            {
                Id = Guid.NewGuid(), TenantId = id, TransitOfficeId = Office, IsEnabled = true, CreatedAt = DateTimeOffset.UtcNow,
            });
            ctx.ProcedureInstances.Add(new ProcedureInstance
            {
                Id = procId, TenantId = id, ProcedureTypeId = ProcType, ReferenceNumber = reference, Status = TramiteEstado.Entregado,
                TransitOfficeId = Office, CreatedByUserId = Guid.NewGuid(), CreatedAt = DateTimeOffset.UtcNow,
            });
            if (atrasados)
            {
                ctx.ProcedureInstanceStatusHistories.Add(new ProcedureInstanceStatusHistory
                {
                    Id = Guid.NewGuid(), TenantId = id, ProcedureInstanceId = procId, FromStatus = TramiteEstado.Preparado,
                    ToStatus = TramiteEstado.Entregado, ChangedAt = DateTimeOffset.UtcNow.AddDays(-9),
                });
            }
        }

        if (usuarios)
        {
            ctx.Tenants.Add(new Tenant
            {
                Id = OtTenant, Code = "ot", LegalName = "OT", TaxId = "800000000", TenantType = "TRANSIT_OFFICE", CreatedAt = DateTimeOffset.UtcNow,
            });
            foreach (var u in new[] { UserX, AdminUser })
            {
                ctx.Users.Add(new User
                {
                    Id = u, Email = $"{u}@ot.test", DisplayName = "U", Status = "active", HomeTenantId = OtTenant, CreatedAt = DateTimeOffset.UtcNow,
                });
            }
        }

        if (scopeFor is { } user)
        {
            var scopeId = Guid.NewGuid();
            ctx.OtUserClientScopes.Add(new OtUserClientScopeEntity
            {
                Id = scopeId, TenantId = OtTenant, UserId = user, TransitOfficeId = Office, Mode = OtUserClientScopeModes.Especificos,
                CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
                Clients = [.. (scopeClients ?? []).Select(c => new OtUserClientScopeClientEntity
                {
                    ScopeId = scopeId, ClientTenantId = c, CreatedAt = DateTimeOffset.UtcNow,
                })],
            });
        }

        ctx.SaveChanges();
        return db;
    }

    private static FlitDbContext NewContext(string dbName) =>
        new(new DbContextOptionsBuilder<FlitDbContext>().UseInMemoryDatabase(dbName).Options);
}
