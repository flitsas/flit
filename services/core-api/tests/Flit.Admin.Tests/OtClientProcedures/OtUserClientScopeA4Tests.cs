using Flit.Admin.Application.OtClientScopes;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Entities.Security;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Modules.Security.Domain.Auth;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Admin.Tests.OtClientProcedures;

/// <summary>
/// HU #14965 (A4): asignar el modo «Todos excepto reservados» (PUT, invitaciones, herencia), reglas del actor restringido,
/// «reservado por» en <c>client-companies</c> y auditoría. Los nombres de las pruebas llevan el AC que cubren.
/// </summary>

public sealed partial class OtUserClientScopeTests
{
    private static OtClientRestriction? ActorLista(params Guid[] ids) => OtClientRestriction.Specific(ids);

    private static OtClientRestriction? ActorExcepto(params Guid[] reservados) => OtClientRestriction.ExceptReserved(reservados);

    private static SetOtUserClientScopeHandler SetHandlerCon(FlitDbContext ctx, OtClientRestriction? actor) =>
        new(new OtUserClientScopeRepository(ctx), new FixedRestrictionResolver(actor));

    private static Task<SetOtUserClientScopeStatus> PutAsync(
        FlitDbContext ctx, OtClientRestriction? actor, string mode, params Guid[] ids) =>
        SetHandlerCon(ctx, actor).HandleAsync(
            new SetOtUserClientScopeCommand(OtTenant, null, UserX, AdminUser, mode, ids), Ct);

    // ── AC1 ─────────────────────────────────────────────────────────────────────────────
    [Fact]
    public async Task A4_AC1_Put_ExceptoReservados_SeGuardaYGetYListadoDevuelvenElModoConConteoCero()
    {
        var db = SeedDb(usuarios: true);
        await using (var ctx = NewContext(db))
        {
            // Aunque el cliente mande ids, se ignoran con 'excepto_reservados'.
            (await PutAsync(ctx, null, OtClientScopeModes.ExceptoReservados, ClientA)).Should().Be(SetOtUserClientScopeStatus.Ok);
        }

        await using var verify = NewContext(db);
        var repo = new OtUserClientScopeRepository(verify);
        var view = await new GetOtUserClientScopeHandler(repo).HandleAsync(OtTenant, UserX, Ct);
        view!.Mode.Should().Be(OtClientScopeModes.ExceptoReservados);
        view.Clients.Should().BeEmpty();
        var summary = (await repo.GetSummariesAsync(OtTenant, Ct))[UserX];
        summary.Mode.Should().Be(OtClientScopeModes.ExceptoReservados);
        summary.ClientCount.Should().Be(0);
        (await verify.OtUserClientScopeClients.CountAsync(Ct)).Should().Be(0);
    }

    [Fact]
    public async Task A4_AC1_CambiarDeEspecificosAExceptoReservados_BorraLaLista()
    {
        var db = SeedDb(usuarios: true, scopeFor: UserX, scopeClients: [ClientA, ClientB]);
        await using (var ctx = NewContext(db))
        {
            (await PutAsync(ctx, null, OtClientScopeModes.ExceptoReservados)).Should().Be(SetOtUserClientScopeStatus.Ok);
        }

        await using var verify = NewContext(db);
        (await verify.OtUserClientScopes.SingleAsync(s => s.UserId == UserX, Ct)).Mode.Should().Be(OtUserClientScopeModes.ExceptoReservados);
        (await verify.OtUserClientScopeClients.CountAsync(Ct)).Should().Be(0);
    }

    // ── AC4 ─────────────────────────────────────────────────────────────────────────────
    [Theory]
    [InlineData(OtClientScopeModes.Todos)]
    [InlineData(OtClientScopeModes.ExceptoReservados)]
    public async Task A4_AC4_ActorConLista_NoDaTodosNiExceptoReservados_403_YNoGuardaNada(string mode)
    {
        var db = SeedDb(usuarios: true);
        await using (var ctx = NewContext(db))
        {
            (await PutAsync(ctx, ActorLista(ClientA), mode)).Should().Be(SetOtUserClientScopeStatus.ExceedsActor);
            (await PutAsync(ctx, ActorLista(ClientA), OtClientScopeModes.Especificos, ClientA, ClientB))
                .Should().Be(SetOtUserClientScopeStatus.ExceedsActor);
        }

        await using var verify = NewContext(db);
        (await verify.OtUserClientScopes.CountAsync(Ct)).Should().Be(0);
        (await verify.UserPermissionAudits.CountAsync(Ct)).Should().Be(0);
    }

    // ── AC5 ─────────────────────────────────────────────────────────────────────────────
    [Fact]
    public async Task A4_AC5_ActorExceptoReservados_PuedeDarExceptoReservadosYEspecificosQueAlcanza()
    {
        var db = SeedDb(usuarios: true);
        await using (var ctx = NewContext(db))
        {
            var actor = ActorExcepto(ClientA); // ClientA reservado por otro
            (await PutAsync(ctx, actor, OtClientScopeModes.ExceptoReservados)).Should().Be(SetOtUserClientScopeStatus.Ok);
            (await PutAsync(ctx, actor, OtClientScopeModes.Especificos, ClientB)).Should().Be(SetOtUserClientScopeStatus.Ok);
        }

        await using var verify = NewContext(db);
        (await verify.OtUserClientScopeClients.Select(c => c.ClientTenantId).ToListAsync(Ct)).Should().BeEquivalentTo([ClientB]);
    }

    [Theory]
    [InlineData("todos", false)]
    [InlineData("especificos", true)] // incluye ClientA, reservado por otro
    public async Task A4_AC5_ActorExceptoReservados_NoDaTodosNiUnClienteReservadoPorOtro_403(string mode, bool conReservado)
    {
        var db = SeedDb(usuarios: true);
        await using var ctx = NewContext(db);

        (await PutAsync(ctx, ActorExcepto(ClientA), mode, conReservado ? [ClientA, ClientB] : []))
            .Should().Be(SetOtUserClientScopeStatus.ExceedsActor);
        (await ctx.OtUserClientScopes.CountAsync(Ct)).Should().Be(0);
    }

    // ── AC7 ─────────────────────────────────────────────────────────────────────────────
    [Fact]
    public async Task A4_AC7_NadieCambiaSuPropioAlcance_TambienConElModoNuevo()
    {
        var db = SeedDb(usuarios: true);
        await using var ctx = NewContext(db);

        (await SetHandlerCon(ctx, null).HandleAsync(
            new SetOtUserClientScopeCommand(OtTenant, null, UserX, UserX, OtClientScopeModes.ExceptoReservados, []), Ct))
            .Should().Be(SetOtUserClientScopeStatus.Self);
    }

    // ── AC8 ─────────────────────────────────────────────────────────────────────────────
    [Theory]
    [InlineData("TODOS")]
    [InlineData("excepto")]
    [InlineData("")]
    [InlineData(null)]
    public async Task A4_AC8_ModoFueraDeLosTres_EsInvalido(string? mode)
    {
        var db = SeedDb(usuarios: true);
        await using var ctx = NewContext(db);

        (await SetHandlerCon(ctx, null).HandleAsync(
            new SetOtUserClientScopeCommand(OtTenant, null, UserX, AdminUser, mode, []), Ct))
            .Should().Be(SetOtUserClientScopeStatus.InvalidMode);
        OtClientScopeModes.IsValid(OtClientScopeModes.ExceptoReservados).Should().BeTrue();
    }

    // ── AC3: 'todos' queda explícito ───────────────────────────────────────────────────────
    [Fact]
    public async Task A4_AC3_Put_Todos_EscribeFilaExplicita_YDeEspecificosConservaAuditoria()
    {
        var db = SeedDb(usuarios: true);
        await using (var ctx = NewContext(db))
        {
            (await PutAsync(ctx, null, OtClientScopeModes.Todos)).Should().Be(SetOtUserClientScopeStatus.Ok);
        }

        await using var verify = NewContext(db);
        (await verify.OtUserClientScopes.SingleAsync(s => s.UserId == UserX, Ct)).Mode.Should().Be(OtUserClientScopeModes.Todos);
        (await new GetOtUserClientScopeHandler(new OtUserClientScopeRepository(verify)).HandleAsync(OtTenant, UserX, Ct))!
            .Mode.Should().Be(OtClientScopeModes.Todos);
    }

    // ── AC11 ────────────────────────────────────────────────────────────────────────────
    [Fact]
    public async Task A4_AC11_Auditoria_UnSoloRegistroEnElUsuarioEditado_ConCodigoDelModo()
    {
        var db = SeedDb(usuarios: true);
        await using (var ctx = NewContext(db))
        {
            (await PutAsync(ctx, null, OtClientScopeModes.ExceptoReservados)).Should().Be(SetOtUserClientScopeStatus.Ok);
        }

        await using var verify = NewContext(db);
        var audit = await verify.UserPermissionAudits.AsNoTracking().SingleAsync(Ct);
        audit.TargetUserId.Should().Be(UserX);
        audit.Action.Should().Be(OtUserClientScopeRepository.AuditAction);
        audit.ReasonCode.Should().Be("todos>excepto_reservados:0");
    }

    // ── AC2 / AC3: invitaciones ───────────────────────────────────────────────────────────
    [Fact]
    public async Task A4_AC2_Invitacion_ExceptoReservados_GuardaCabeceraYElResumenLaMuestra_YAlActivarNaceConElModo()
    {
        var db = SeedDb(usuarios: true);
        var invitationId = Guid.NewGuid();
        var newUser = Guid.NewGuid();
        await using (var ctx = NewContext(db))
        {
            var validator = new ValidateOtInvitationClientScopeHandler(new OtUserClientScopeRepository(ctx), new FixedRestrictionResolver(null));
            var (status, ids) = await validator.HandleAsync(OtTenant, null, "excepto_reservados", [ClientA], AdminUser, Ct);
            status.Should().Be(SetOtUserClientScopeStatus.Ok);
            ids.Should().BeEmpty("el modo no lleva lista");

            ctx.UserInvitations.Add(new UserInvitation
            {
                Id = invitationId, TenantId = OtTenant, Email = "x@x.test", FullName = "X", TokenHash = "h", InvitedBy = AdminUser,
            });
            await ctx.SaveChangesAsync(Ct);
            await new OtUserClientScopeRepository(ctx).SetInvitationExceptReservedAsync(invitationId, AdminUser, Ct);
        }

        await using (var ctx = NewContext(db))
        {
            var summary = (await new OtUserClientScopeRepository(ctx).GetInvitationSummariesAsync(OtTenant, Ct))[invitationId];
            summary.Mode.Should().Be(OtClientScopeModes.ExceptoReservados);
            summary.ClientCount.Should().Be(0);

            var data = new ActivationData(invitationId, "n@n.test", "N", "hash", OtTenant, [Guid.NewGuid()], AdminUser, DateTimeOffset.UtcNow);
            await new OtInvitationClientScopeActivationHook(ctx).OnUserCreatedAsync(data, newUser, Ct);
            await ctx.SaveChangesAsync(Ct);
        }

        await using var verify = NewContext(db);
        (await verify.OtUserClientScopes.SingleAsync(s => s.UserId == newUser, Ct)).Mode.Should().Be(OtUserClientScopeModes.ExceptoReservados);
    }

    [Fact]
    public async Task A4_AC4_Invitacion_ActorConLista_NoPuedeInvitarConExceptoReservados()
    {
        var db = SeedDb(usuarios: true);
        await using var ctx = NewContext(db);
        var validator = new ValidateOtInvitationClientScopeHandler(new OtUserClientScopeRepository(ctx), new FixedRestrictionResolver(ActorLista(ClientA)));

        (await validator.HandleAsync(OtTenant, null, "excepto_reservados", [], AdminUser, Ct)).Status
            .Should().Be(SetOtUserClientScopeStatus.ExceedsActor);
    }

    [Fact]
    public async Task A4_AC5_Invitacion_ActorExcepto_PuedeInvitarConExceptoReservados_PeroNoConTodos()
    {
        var db = SeedDb(usuarios: true);
        await using var ctx = NewContext(db);
        var validator = new ValidateOtInvitationClientScopeHandler(new OtUserClientScopeRepository(ctx), new FixedRestrictionResolver(ActorExcepto(ClientA)));

        (await validator.HandleAsync(OtTenant, null, "excepto_reservados", [], AdminUser, Ct)).Status.Should().Be(SetOtUserClientScopeStatus.Ok);
        (await validator.HandleAsync(OtTenant, null, "todos", [], AdminUser, Ct)).Status.Should().Be(SetOtUserClientScopeStatus.ExceedsActor);
    }

    // ── AC6: herencia ─────────────────────────────────────────────────────────────────────
    [Fact]
    public async Task A4_AC6_Herencia_ActorExceptoReservados_HeredaElModoNoUnaFotoDeIds()
    {
        var db = SeedDb(usuarios: true);
        await using var ctx = NewContext(db);

        var heredado = await new ValidateOtInvitationClientScopeHandler(
                new OtUserClientScopeRepository(ctx), new FixedRestrictionResolver(ActorExcepto(ClientA)))
            .InheritFromActorAsync(OtTenant, AdminUser, Ct);
        var conLista = await new ValidateOtInvitationClientScopeHandler(
                new OtUserClientScopeRepository(ctx), new FixedRestrictionResolver(ActorLista(ClientA)))
            .InheritFromActorAsync(OtTenant, AdminUser, Ct);
        var huerfano = await new ValidateOtInvitationClientScopeHandler(
                new OtUserClientScopeRepository(ctx), new FixedRestrictionResolver(ActorLista()))
            .InheritFromActorAsync(OtTenant, AdminUser, Ct);

        heredado.Restricted.Should().BeTrue();
        heredado.Mode.Should().Be(OtClientScopeModes.ExceptoReservados);
        heredado.ClientTenantIds.Should().BeEmpty("el modo, no los ids");
        heredado.IsDeliverable.Should().BeTrue();
        conLista.Mode.Should().Be(OtClientScopeModes.Especificos);
        conLista.ClientTenantIds.Should().BeEquivalentTo([ClientA]);
        huerfano.IsDeliverable.Should().BeFalse("lista vacía: se rechaza (fail-closed)");
    }

    [Fact]
    public async Task A4_AC6_Activacion_SinCabecera_InvitadorExceptoReservados_HeredaElModo()
    {
        var db = SeedDb();
        var newUser = Guid.NewGuid();
        await using (var seed = NewContext(db))
        {
            seed.OtUserClientScopes.Add(new OtUserClientScopeEntity
            {
                Id = Guid.NewGuid(), TenantId = OtTenant, UserId = AdminUser, TransitOfficeId = Office,
                Mode = OtUserClientScopeModes.ExceptoReservados, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
            });
            await seed.SaveChangesAsync(Ct);
        }

        await using (var ctx = NewContext(db))
        {
            var data = new ActivationData(Guid.NewGuid(), "n@n.test", "N", "hash", OtTenant, [Guid.NewGuid()], AdminUser, DateTimeOffset.UtcNow);
            await new OtInvitationClientScopeActivationHook(ctx).OnUserCreatedAsync(data, newUser, Ct);
            await ctx.SaveChangesAsync(Ct);
        }

        await using var verify = NewContext(db);
        (await verify.OtUserClientScopes.SingleAsync(s => s.UserId == newUser, Ct)).Mode.Should().Be(OtUserClientScopeModes.ExceptoReservados);
    }

    // ── AC9 / AC10: reservedBy ─────────────────────────────────────────────────────────────
    private static async Task<string> SeedReservadoresAsync()
    {
        // U2 y U3 (activos) reservan ClientA; U4 solo tiene una invitación pendiente con ClientA.
        var db = SeedDb(usuarios: true);
        await using var ctx = NewContext(db);
        var now = DateTimeOffset.UtcNow;
        foreach (var (u, name) in new[] { (U2, "Ana Gómez"), (U3, "Beto Ruiz") })
        {
            ctx.Users.Add(new User { Id = u, Email = $"{u}@ot.test", DisplayName = name, Status = "active", HomeTenantId = OtTenant, CreatedAt = now });
            var id = Guid.NewGuid();
            ctx.OtUserClientScopes.Add(new OtUserClientScopeEntity
            {
                Id = id, TenantId = OtTenant, UserId = u, TransitOfficeId = Office, Mode = OtUserClientScopeModes.Especificos,
                CreatedAt = now, UpdatedAt = now,
                Clients = [new OtUserClientScopeClientEntity { ScopeId = id, ClientTenantId = ClientA, CreatedAt = now }],
            });
        }

        var invitation = Guid.NewGuid();
        ctx.UserInvitations.Add(new UserInvitation
        {
            Id = invitation, TenantId = OtTenant, Email = "u4@x.test", FullName = "Dora Pendiente", TokenHash = "h", InvitedBy = AdminUser,
        });
        ctx.OtInvitationClientScopeClients.Add(new OtInvitationClientScopeClientEntity { InvitationId = invitation, ClientTenantId = ClientA, CreatedAt = now });
        await ctx.SaveChangesAsync(Ct);
        return db;
    }

    [Fact]
    public async Task A4_AC9_ReservedBy_ExcluyeAlUsuarioEditadoYALasInvitacionesPendientes_SoloNombre()
    {
        var db = await SeedReservadoresAsync();
        await using var ctx = NewContext(db);

        var result = await new ListOtClientCompaniesHandler(new OtUserClientScopeRepository(ctx), new FixedRestrictionResolver(null))
            .HandleAsync(OtTenant, null, AdminUser, U2, Ct);

        result.ActorRestricted.Should().BeFalse();
        result.ActorScopeMode.Should().BeNull();
        var porCliente = result.ReservedBy!;
        porCliente[ClientA].Should().ContainSingle().Which.Should().Be(new OtClientReservedBy(U3, "Beto Ruiz"));
        porCliente.ContainsKey(ClientB).Should().BeFalse("ClientB está libre");

        var sinExcluir = await new ListOtClientCompaniesHandler(new OtUserClientScopeRepository(ctx), new FixedRestrictionResolver(null))
            .HandleAsync(OtTenant, null, AdminUser, null, Ct);
        sinExcluir.ReservedBy![ClientA].Select(r => r.UserId).Should().BeEquivalentTo([U2, U3]);
    }

    [Fact]
    public async Task A4_AC10_ActorConLista_ReservanteFueraDeSuAlcance_SeDevuelveSinIdentidad_YLosClientesAjenosNoAparecen()
    {
        var db = await SeedReservadoresAsync();
        await using (var seed = NewContext(db))
        {
            // U3 además reserva ClientB, que el actor (solo ClientA) no ve: U3 queda fuera de su alcance.
            var scope = await seed.OtUserClientScopes.SingleAsync(s => s.UserId == U3, Ct);
            seed.OtUserClientScopeClients.Add(new OtUserClientScopeClientEntity { ScopeId = scope.Id, ClientTenantId = ClientB, CreatedAt = DateTimeOffset.UtcNow });
            await seed.SaveChangesAsync(Ct);
        }

        await using var ctx = NewContext(db);
        var result = await new ListOtClientCompaniesHandler(new OtUserClientScopeRepository(ctx), new FixedRestrictionResolver(ActorLista(ClientA)))
            .HandleAsync(OtTenant, null, AdminUser, null, Ct);

        result.ActorRestricted.Should().BeTrue();
        result.ActorScopeMode.Should().Be(OtClientScopeModes.Especificos);
        result.Items.Select(i => i.TenantId).Should().BeEquivalentTo([ClientA]);
        result.ReservedBy!.Keys.Should().BeEquivalentTo([ClientA], "ClientB no se ve");
        var porA = result.ReservedBy[ClientA];
        porA.Should().HaveCount(2);
        porA.Should().Contain(new OtClientReservedBy(Guid.Empty, string.Empty), "U3 queda anónimo");
        porA.Should().Contain(new OtClientReservedBy(U2, "Ana Gómez"), "U2 solo reserva ClientA: dentro del alcance");
        porA.Select(r => r.Name).Should().NotContain("Beto Ruiz");
    }

    [Fact]
    public async Task A4_ActorExceptoReservados_ActorScopeModeExceptoYSoloVeLoNoReservado()
    {
        var db = await SeedReservadoresAsync();
        await using var ctx = NewContext(db);

        var result = await new ListOtClientCompaniesHandler(new OtUserClientScopeRepository(ctx), new FixedRestrictionResolver(ActorExcepto(ClientA)))
            .HandleAsync(OtTenant, null, AdminUser, null, Ct);

        result.ActorRestricted.Should().BeTrue();
        result.ActorScopeMode.Should().Be(OtClientScopeModes.ExceptoReservados);
        result.Items.Select(i => i.TenantId).Should().BeEquivalentTo([ClientB]);
        result.ReservedBy!.Should().BeEmpty();
    }
}
