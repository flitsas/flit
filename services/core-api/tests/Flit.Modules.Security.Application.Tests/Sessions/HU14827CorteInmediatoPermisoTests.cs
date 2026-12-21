using Flit.Modules.Security.Application.PermissionOverrides;
using Flit.Modules.Security.Application.PermissionOverrides.GrantModule;
using Flit.Modules.Security.Application.Roles;
using Flit.Modules.Security.Application.UserRoles;
using Flit.Modules.Security.Domain.PermissionOverrides;
using Flit.Modules.Security.Domain.Roles;
using Flit.Modules.Security.Domain.Sessions;
using Flit.Modules.Security.Domain.UserRoles;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Modules.Security.Application.Tests.Sessions;

/// <summary>Épica #14492, HU #14827 (ADR-0097, A1): corte inmediato al cambiar el conjunto de permisos efectivos o el rol.</summary>
public sealed class HU14827CorteInmediatoPermisoTests
{
    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly Guid RoleId = Guid.NewGuid();
    private static readonly Guid EditorId = Guid.NewGuid();
    private static readonly Guid Persona = Guid.NewGuid();
    private static readonly PermissionCatalogEntry Reportes = new(Guid.NewGuid(), "reportes.read", "Reportes", "reportes", "tramites", "true");
    private static readonly PermissionCatalogEntry Otro = new(Guid.NewGuid(), "otro.read", "Otro", "otro", "tramites", "true");

    /// <summary>Mundo en memoria: un rol con permisos, personas asignadas y permisos individuales. Calcula con el calculador real.</summary>
    private sealed class World : IEffectivePermissionsReader, IUserSessionCutoff
    {
        public HashSet<string> RolePerms { get; } = new(StringComparer.Ordinal);
        public HashSet<Guid> UsersInRole { get; } = [];
        public List<UserPermissionOverride> Overrides { get; } = [];
        public List<IReadOnlyCollection<Guid>> Cuts { get; } = [];

        private static string SlugOf(Guid id) => id == Reportes.Id ? Reportes.Slug : Otro.Slug;

        private EffectivePermissionsSnapshot Snap(IEnumerable<Guid> users) => new(users.ToDictionary(
            u => u,
            u => (IReadOnlySet<string>)EffectivePermissionsCalculator.Compute(
                [.. RolePerms],
                [.. Overrides.Where(o => o.UserId == u).Select(o => new EffectivePermissionOverride(SlugOf(o.PermissionId), o.ProductCode, o.Effect))],
                _ => true).ToHashSet(StringComparer.Ordinal)));

        public Task<EffectivePermissionsSnapshot> ForUsersAsync(Guid tenantId, IReadOnlyCollection<Guid> userIds, CancellationToken ct) =>
            Task.FromResult(Snap(userIds));

        public Task<EffectivePermissionsSnapshot> ForRoleUsersAsync(Guid roleId, CancellationToken ct) => Task.FromResult(Snap(UsersInRole));

        public Task<int> CutAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct)
        {
            Cuts.Add(userIds.ToList());
            return Task.FromResult(userIds.Count);
        }
    }

    private readonly World _world = new();
    private readonly IUserPermissionOverrideRepository _repo = Substitute.For<IUserPermissionOverrideRepository>();

    private ManageUserPermissionOverridesHandler Overrides()
    {
        foreach (var p in new[] { Reportes, Otro })
        {
            _repo.GetPermissionAsync(p.Id, Arg.Any<CancellationToken>()).Returns(p);
        }

        _repo.ListActiveAsync(Tenant, Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(ci => _world.Overrides.Where(o => o.UserId == ci.ArgAt<Guid>(1)).ToList());
        _repo.GetRolePermissionIdsAsync(Tenant, Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new HashSet<Guid> { Reportes.Id, Otro.Id });
        _repo.ListEnforcedPermissionsAsync(Arg.Any<CancellationToken>()).Returns([Reportes, Otro]);
        _repo.ApplyAsync(Tenant, Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<IReadOnlyList<UserPermissionOverride>>(),
                Arg.Any<IReadOnlyList<UserPermissionAuditEntry>>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                _world.Overrides.RemoveAll(o => ci.ArgAt<IReadOnlyList<Guid>>(2).Contains(o.Id));
                _world.Overrides.AddRange(ci.ArgAt<IReadOnlyList<UserPermissionOverride>>(3));
                return Task.CompletedTask;
            });
        return new ManageUserPermissionOverridesHandler(
            _repo, new PermissionCapCalculator(_repo), new GrantModuleOverridesHandler(_repo), [],
            sessionCutoff: new SessionCutoffCoordinator(_world, _world));
    }

    private static UserPermissionOverride Ov(Guid user, PermissionCatalogEntry p, string effect) =>
        new(Guid.NewGuid(), Tenant, user, p.ProductCode, p.Id, effect, PermissionOverrideSources.Individual, null, EditorId);

    // --- Excepción por persona ---

    [Fact]
    public async Task Quitar_permiso_por_excepcion_corta_a_la_persona()
    {
        _world.RolePerms.Add(Reportes.Slug);
        var sut = Overrides();

        await sut.SetAsync(Tenant, new OverrideActor(EditorId, true), Persona, Reportes.Id, "deny", TestContext.Current.CancellationToken);

        _world.Cuts.Should().ContainSingle().Which.Should().BeEquivalentTo([Persona]);
    }

    [Fact]
    public async Task Permiso_anadido_sin_quitar_ninguno_tambien_corta()
    {
        var sut = Overrides();

        await sut.SetAsync(Tenant, new OverrideActor(EditorId, true), Persona, Reportes.Id, "allow", TestContext.Current.CancellationToken);

        _world.Cuts.Should().ContainSingle().Which.Should().BeEquivalentTo([Persona]);
    }

    [Fact]
    public async Task Permiso_quitado_pero_cubierto_por_el_rol_no_corta()
    {
        _world.RolePerms.Add(Reportes.Slug);
        _world.Overrides.Add(Ov(Persona, Reportes, "allow"));
        var sut = Overrides();

        var quitado = await sut.RemoveAsync(Tenant, new OverrideActor(EditorId, true), Persona, Reportes.Id, TestContext.Current.CancellationToken);

        quitado.Should().BeTrue();
        _world.Overrides.Should().BeEmpty();
        _world.Cuts.Should().BeEmpty();
    }

    [Fact]
    public async Task Quien_edita_no_se_corta()
    {
        _world.RolePerms.Add(Reportes.Slug);
        var sut = Overrides();

        await sut.SetAsync(Tenant, new OverrideActor(EditorId, true), EditorId, Reportes.Id, "deny", TestContext.Current.CancellationToken);

        _world.Overrides.Should().ContainSingle();
        _world.Cuts.Should().BeEmpty();
    }

    [Fact]
    public async Task Persona_sin_sesion_el_cambio_se_guarda_y_queda_la_marca_para_su_proximo_login()
    {
        // El handler no distingue sesiones: guarda el cambio y fija la marca; un login posterior (iat > marca) no se ve afectado.
        _world.RolePerms.Add(Reportes.Slug);
        var sut = Overrides();

        await sut.SetAsync(Tenant, new OverrideActor(EditorId, true), Persona, Reportes.Id, "deny", TestContext.Current.CancellationToken);

        _world.Overrides.Should().ContainSingle(o => o.UserId == Persona && o.Effect == "deny");
        _world.Cuts.Should().HaveCount(1);
    }

    // --- Permisos de un rol con varias personas ---

    [Fact]
    public async Task Quitar_permiso_a_un_rol_con_varias_personas_corta_a_todas_en_una_sola_sentencia()
    {
        var personas = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToList();
        personas.ForEach(p => _world.UsersInRole.Add(p));
        _world.RolePerms.UnionWith([Reportes.Slug, Otro.Slug]);
        var roles = Substitute.For<IRoleRepository>();
        roles.GetByIdAsync(RoleId, Arg.Any<CancellationToken>())
            .Returns(new RoleDetail(RoleId, "COMPANY", "R", "R", null, false, true,
                [new PermissionSlug(Reportes.Id, Reportes.Slug, "x"), new PermissionSlug(Otro.Id, Otro.Slug, "y")]));
        roles.SetPermissionsAsync(RoleId, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                _world.RolePerms.Remove(Otro.Slug);
                return Task.CompletedTask;
            });
        var sut = new SetRolePermissionsHandler(roles, new SessionCutoffCoordinator(_world, _world));

        await sut.HandleAsync(new SetRolePermissionsCommand(RoleId, [Reportes.Id], EditorUserId: personas[0]), TestContext.Current.CancellationToken);

        var corte = _world.Cuts.Should().ContainSingle().Subject;
        corte.Should().BeEquivalentTo(personas.Skip(1)); // quien edita (personas[0]) no se corta
    }

    [Fact]
    public async Task Rol_sin_cambio_efectivo_no_corta_a_nadie()
    {
        _world.UsersInRole.Add(Persona);
        _world.RolePerms.Add(Reportes.Slug);
        var roles = Substitute.For<IRoleRepository>();
        roles.GetByIdAsync(RoleId, Arg.Any<CancellationToken>())
            .Returns(new RoleDetail(RoleId, "COMPANY", "R", "R", null, false, true, [new PermissionSlug(Reportes.Id, Reportes.Slug, "x")]));
        var sut = new SetRolePermissionsHandler(roles, new SessionCutoffCoordinator(_world, _world));

        await sut.HandleAsync(new SetRolePermissionsCommand(RoleId, [Reportes.Id]), TestContext.Current.CancellationToken);

        _world.Cuts.Should().BeEmpty();
    }

    // --- Cambio de rol ---

    [Fact]
    public async Task Cambio_de_rol_corta_a_la_persona_y_no_a_quien_lo_hace()
    {
        var repo = Substitute.For<IUserRoleAssignmentRepository>();
        var nuevoRol = Guid.NewGuid();
        repo.UserBelongsToTenantAsync(Persona, Tenant, Arg.Any<CancellationToken>()).Returns(true);
        repo.GetTenantTargetEntityTypeAsync(Tenant, Arg.Any<CancellationToken>()).Returns("COMPANY");
        repo.GetActiveRoleAsync(nuevoRol, Arg.Any<CancellationToken>()).Returns(new RoleForAssignmentSnapshot(nuevoRol, "COMPANY", null, "tramites"));
        repo.GetActiveAssignmentsAsync(Persona, Tenant, Arg.Any<CancellationToken>())
            .Returns(new List<UserRoleAssignmentSnapshot> { new(Guid.NewGuid(), Persona, Guid.NewGuid()) });
        var sut = new AssignRoleHandler(repo, null, new SessionCutoffCoordinator(_world, _world));

        await sut.HandleAsync(new AssignRoleCommand(Tenant, Persona, nuevoRol, EditorId), TestContext.Current.CancellationToken);

        _world.Cuts.Should().ContainSingle().Which.Should().BeEquivalentTo([Persona]);
    }

    [Fact]
    public async Task Quitar_la_asignacion_de_rol_corta_a_la_persona()
    {
        var repo = Substitute.For<IUserRoleAssignmentRepository>();
        repo.GetActiveAssignmentAsync(Persona, Tenant, RoleId, Arg.Any<CancellationToken>())
            .Returns(new UserRoleAssignmentSnapshot(Guid.NewGuid(), Persona, RoleId));
        var sut = new RemoveRoleAssignmentHandler(repo, null, new SessionCutoffCoordinator(_world, _world));

        await sut.HandleAsync(Persona, Tenant, RoleId, EditorId, TestContext.Current.CancellationToken);

        _world.Cuts.Should().ContainSingle().Which.Should().BeEquivalentTo([Persona]);
    }
}
