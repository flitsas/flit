using Flit.Modules.Security.Application.Auth.BulkInvitation;
using Flit.Modules.Security.Application.Auth.UpdateInvitationRoles;
using Flit.Modules.Security.Domain.Auth;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Modules.Security.Application.Tests.Auth;

/// <summary>HU #14955 — corregir los roles de una invitación pendiente.</summary>
public sealed class UpdateInvitationRolesHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid InvitationId = Guid.NewGuid();
    private static readonly Guid Editor = Guid.NewGuid();
    private static readonly Guid RoleA = Guid.NewGuid();
    private static readonly Guid RoleB = Guid.NewGuid();
    private static readonly Guid RoleAdmin = Guid.NewGuid();
    private static readonly Guid RoleSuper = Guid.NewGuid();

    private readonly IInvitationRepository _repo = Substitute.For<IInvitationRepository>();
    private readonly IInvitationScopePolicy _policy = Substitute.For<IInvitationScopePolicy>();
    private readonly UpdateInvitationRolesHandler _handler;

    public UpdateInvitationRolesHandlerTests()
    {
        _handler = new UpdateInvitationRolesHandler(_repo, _policy);
        _repo.FindForEditAsync(InvitationId, Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new InvitationForEdit(InvitationId, TenantId, "pending", [RoleA]));
        _repo.RoleExistsInTenantAsync(TenantId, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        _repo.ReplaceRolesAsync(InvitationId, Arg.Any<IReadOnlyList<Guid>>(), Editor, Arg.Any<CancellationToken>()).Returns(true);
        _policy.ResolveAsync(Arg.Any<InvitationScopeContext>(), Arg.Any<CancellationToken>()).Returns(
            InvitationScopeDecision.Permitted(InvitationTargetKind.Company,
            [
                new InvitationRoleOption(RoleA, "a", "A", true, null),
                new InvitationRoleOption(RoleB, "b", "B", true, null),
                new InvitationRoleOption(RoleAdmin, "AdminCompany", "Admin", false, InvitationScopeReasons.AdminRoleNotAssignable),
                new InvitationRoleOption(RoleSuper, "SuperAdmin", "Super", false, InvitationScopeReasons.SuperAdminRoleNotAssignable),
            ]));
    }

    private static InvitationRoleEditor Ed() => new(Editor, TenantId, ["AdminCompany"], InvitationChannel.Security);

    private static UpdateInvitationRolesCommand Cmd(params Guid[] roles) =>
        new(InvitationId, TenantId, roles, Editor, Ed());

    [Fact]
    public async Task AC1_PendienteConRolesValidos_ReemplazaRoles()
    {
        var result = await _handler.HandleAsync(Cmd(RoleA, RoleB, RoleB), TestContext.Current.CancellationToken);

        result.RoleIds.Should().Equal(RoleA, RoleB);
        await _repo.Received(1).ReplaceRolesAsync(
            InvitationId, Arg.Is<IReadOnlyList<Guid>>(l => l.SequenceEqual(new[] { RoleA, RoleB })), Editor, Arg.Any<CancellationToken>());
        // No toca token ni reenvío.
        await _repo.DidNotReceiveWithAnyArgs().UpdateResendAsync(default, default!, default, default, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("accepted")]
    [InlineData("cancelled")]
    public async Task AC2_NoPendiente_409(string status)
    {
        _repo.FindForEditAsync(InvitationId, Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new InvitationForEdit(InvitationId, TenantId, status, [RoleA]));

        await _handler.Invoking(h => h.HandleAsync(Cmd(RoleB), TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvitationNotPendingException>();
        await _repo.DidNotReceiveWithAnyArgs().ReplaceRolesAsync(default, default!, default, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task AC2b_CarreraConAceptar_ElRepoDevuelveFalse_409()
    {
        _repo.ReplaceRolesAsync(InvitationId, Arg.Any<IReadOnlyList<Guid>>(), Editor, Arg.Any<CancellationToken>()).Returns(false);

        await _handler.Invoking(h => h.HandleAsync(Cmd(RoleB), TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvitationNotPendingException>();
    }

    [Fact]
    public async Task AC3_FueraDeAlcanceOInexistente_404()
    {
        _repo.FindForEditAsync(InvitationId, Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).Returns((InvitationForEdit?)null);

        await _handler.Invoking(h => h.HandleAsync(Cmd(RoleB), TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvitationNotFoundException>();
    }

    [Fact]
    public async Task AC4_SinRoles_Rechazado()
    {
        await _handler.Invoking(h => h.HandleAsync(Cmd(), TestContext.Current.CancellationToken))
            .Should().ThrowAsync<NoRolesSelectedException>();
    }

    [Fact]
    public async Task AC5_SuperAdminNoAsignable_422()
    {
        var ex = await _handler.Invoking(h => h.HandleAsync(Cmd(RoleSuper), TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvitationRoleNotAllowedException>();
        ex.Which.Reason.Should().Be(InvitationScopeReasons.SuperAdminRoleNotAssignable);
        await _repo.DidNotReceiveWithAnyArgs().ReplaceRolesAsync(default, default!, default, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task AC5b_RolAdminSinPermisoParaRepartirlo_422()
    {
        var ex = await _handler.Invoking(h => h.HandleAsync(Cmd(RoleAdmin), TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvitationRoleNotAllowedException>();
        ex.Which.Reason.Should().Be(InvitationScopeReasons.AdminRoleNotAssignable);
    }

    [Fact]
    public async Task AC5c_AlcanceDenegado_OtRolDeOtroTenant_422()
    {
        _policy.ResolveAsync(Arg.Any<InvitationScopeContext>(), Arg.Any<CancellationToken>())
            .Returns(InvitationScopeDecision.Denied(InvitationScopeReasons.TargetNotTransitOffice));

        var ex = await _handler.Invoking(h => h.HandleAsync(Cmd(RoleA), TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvitationRoleNotAllowedException>();
        ex.Which.Reason.Should().Be(InvitationScopeReasons.TargetNotTransitOffice);
    }

    [Fact]
    public async Task AC5d_RolInexistenteEnElTenant_NoEncontrado()
    {
        _repo.RoleExistsInTenantAsync(TenantId, RoleB, Arg.Any<CancellationToken>()).Returns(false);

        await _handler.Invoking(h => h.HandleAsync(Cmd(RoleB), TestContext.Current.CancellationToken))
            .Should().ThrowAsync<Flit.Modules.Security.Domain.Auth.RoleNotFoundException>();
    }

    [Fact]
    public async Task AC6_RutaDeHijas_SinEditor_NoUsaLaPolitica_PeroValidaRolEnElTenantDeLaInvitacion()
    {
        await _handler.HandleAsync(new UpdateInvitationRolesCommand(InvitationId, TenantId, [RoleB], Editor, null), TestContext.Current.CancellationToken);

        await _policy.DidNotReceiveWithAnyArgs().ResolveAsync(default!, TestContext.Current.CancellationToken);
        await _repo.Received(1).ReplaceRolesAsync(InvitationId, Arg.Any<IReadOnlyList<Guid>>(), Editor, Arg.Any<CancellationToken>());
    }
}
