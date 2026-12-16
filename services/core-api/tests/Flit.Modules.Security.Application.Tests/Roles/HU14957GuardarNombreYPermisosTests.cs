using Flit.Modules.Security.Application.Roles;
using Flit.Modules.Security.Domain.Roles;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Modules.Security.Application.Tests.Roles;

/// <summary>HU #14957 — nombre y permisos del rol se guardan en una sola operación.</summary>
public sealed class HU14957GuardarNombreYPermisosTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid RoleId = Guid.NewGuid();
    private static readonly Guid PermId = Guid.NewGuid();
    private static readonly PermissionInfo Perm = new(PermId, "tramites.read", "Ver", "tramites", "tramites");

    private readonly IRoleRepository _repo = Substitute.For<IRoleRepository>();

    private static RoleDetail Role(string code = "contador", string name = "Contador", bool system = false, Guid? tenant = null) =>
        new(RoleId, "COMPANY", code, name, "desc", system, true, [], "tramites", tenant ?? TenantId);

    public HU14957GuardarNombreYPermisosTests()
    {
        _repo.GetEnabledProductCodesAsync(TenantId, Arg.Any<CancellationToken>())
            .Returns(new HashSet<string> { "plataforma", "tramites" });
        _repo.GetPermissionInfosAsync(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(ci => (IReadOnlyList<PermissionInfo>)new[] { Perm }.Where(p => ci.Arg<IReadOnlyList<Guid>>().Contains(p.Id)).ToList());
        _repo.GetVisibleToTenantAsync(TenantId, RoleId, Arg.Any<CancellationToken>()).Returns(Role());
        _repo.GetByIdAsync(RoleId, Arg.Any<CancellationToken>()).Returns(Role());
    }

    private SetTenantRolePermissionsHandler Tenant() => new(_repo);

    private static SetTenantRolePermissionsCommand TenantCmd(string? name, string? desc = null) =>
        new(TenantId, RoleId, [PermId], ["tramites.read"], null, name, desc);

    [Fact]
    public async Task AC1_Compania_NombreYPermisos_UnaSolaOperacion()
    {
        await Tenant().HandleAsync(TenantCmd("  Contador Senior "), TestContext.Current.CancellationToken);

        await _repo.Received(1).SaveDetailsAndPermissionsAsync(
            RoleId, "Contador Senior", "desc", Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>());
        await _repo.DidNotReceiveWithAnyArgs().SetPermissionsAsync(default, default!, TestContext.Current.CancellationToken);
        await _repo.DidNotReceiveWithAnyArgs().UpdateDetailsAsync(default, default!, default, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task AC1b_Compania_Descripcion_ConNombre()
    {
        await Tenant().HandleAsync(TenantCmd("Contador Senior", " Nueva "), TestContext.Current.CancellationToken);

        await _repo.Received(1).SaveDetailsAndPermissionsAsync(
            RoleId, "Contador Senior", "Nueva", Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AC2_SinNombre_Retrocompatible_SoloPermisos()
    {
        await Tenant().HandleAsync(TenantCmd(null), TestContext.Current.CancellationToken);

        await _repo.Received(1).SetPermissionsAsync(RoleId, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>());
        await _repo.DidNotReceiveWithAnyArgs().SaveDetailsAndPermissionsAsync(default, default, default, default!, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AC3_NombreVacio_NoTocaNada(string name)
    {
        await Tenant()
            .Invoking(h => h.HandleAsync(TenantCmd(name), TestContext.Current.CancellationToken))
            .Should().ThrowAsync<RoleNameEmptyException>();

        await _repo.DidNotReceiveWithAnyArgs().SetPermissionsAsync(default, default!, TestContext.Current.CancellationToken);
        await _repo.DidNotReceiveWithAnyArgs().SaveDetailsAndPermissionsAsync(default, default, default, default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task AC3b_NombreMayorA100_NoTocaNada()
    {
        await Tenant()
            .Invoking(h => h.HandleAsync(TenantCmd(new string('x', 101)), TestContext.Current.CancellationToken))
            .Should().ThrowAsync<RoleNameTooLongException>();

        await _repo.DidNotReceiveWithAnyArgs().SaveDetailsAndPermissionsAsync(default, default, default, default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task AC4_RolDeSistema_SeRenombra_ElCodeNoViaja_Bug15093()
    {
        _repo.GetByIdAsync(RoleId, Arg.Any<CancellationToken>()).Returns(Role("SuperAdmin", "Super Administrador", system: true));
        var handler = new SetRolePermissionsHandler(_repo);

        await handler.HandleAsync(
            new SetRolePermissionsCommand(RoleId, [PermId], null, "Otro nombre"),
            TestContext.Current.CancellationToken);

        await _repo.Received(1).SaveDetailsAndPermissionsAsync(
            RoleId, "Otro nombre", "desc", Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>());
        await _repo.DidNotReceiveWithAnyArgs().SetPermissionsAsync(default, default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task AC4b_RolAdminProducto_SeRenombra_MismoNombreSoloPermisos()
    {
        _repo.GetByIdAsync(RoleId, Arg.Any<CancellationToken>()).Returns(Role("admin_tramites", "Admin Trámites"));
        var handler = new SetRolePermissionsHandler(_repo);

        await handler.HandleAsync(new SetRolePermissionsCommand(RoleId, [], null, "Otro"), TestContext.Current.CancellationToken);
        await _repo.Received(1).SaveDetailsAndPermissionsAsync(
            RoleId, "Otro", "desc", Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>());

        // Mismo nombre que el actual = no es un renombrado: solo permisos.
        await handler.HandleAsync(new SetRolePermissionsCommand(RoleId, [], null, "Admin Trámites"), TestContext.Current.CancellationToken);
        await _repo.Received(1).SetPermissionsAsync(RoleId, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AC5_SuperAdminRolNormal_Renombra_ElCodeNoCambia()
    {
        var handler = new SetRolePermissionsHandler(_repo);

        await handler.HandleAsync(new SetRolePermissionsCommand(RoleId, [PermId], null, "Contador 2"), TestContext.Current.CancellationToken);

        // El repositorio solo recibe nombre y descripción; el code nunca viaja. Nombre repetido se permite (sin consulta de unicidad).
        await _repo.Received(1).SaveDetailsAndPermissionsAsync(
            RoleId, "Contador 2", "desc", Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>());
        await _repo.DidNotReceiveWithAnyArgs().CodeExistsAsync(default!, default!, TestContext.Current.CancellationToken);
    }
}
