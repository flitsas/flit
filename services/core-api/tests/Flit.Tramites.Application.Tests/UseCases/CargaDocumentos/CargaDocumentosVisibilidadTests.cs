using FluentAssertions;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.ConsolidadoLotes;
using Flit.Tramites.Domain.Entities.ConsolidadoLotes;
using Flit.Tramites.Domain.Repositories;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.CargaDocumentos;

/// <summary>HU #14994 — trámites visibles por perfil (Gestor, Super Admin con compañía elegida, OT con alcance) y por canal.</summary>
public sealed class CargaDocumentosVisibilidadTests
{
    private static readonly Guid CompaniaA = Guid.NewGuid();
    private static readonly Guid CompaniaB = Guid.NewGuid();
    private static readonly Guid UsuarioId = Guid.NewGuid();

    private static ProcedureInstanceRef Tramite(Guid tenant, string n) =>
        new(Guid.NewGuid(), tenant, $"FLT-{n}", $"AAA{n}");

    private static CargaDocumentosVisibilidad Crear(params ILoteSeleccionResolver[] resolvers) =>
        new(new LoteSeleccionResolverPorOrigen(resolvers));

    [Fact]
    public async Task Gestor_solo_ve_los_de_su_compania()
    {
        var a = Tramite(CompaniaA, "001");
        var b = Tramite(CompaniaB, "002");
        // El resolver "filtra=false" simula una fuga: devuelve también el de B. La defensa por tenant lo recorta.
        var resolver = new ResolverFalso(ConsolidadoExportOrigin.Tramites, a, b) { Filtra = false };
        var sut = Crear(resolver);

        var visibles = await sut.ResolverVisiblesAsync(
            CargaDocumentosPrincipal.DeUsuario(UsuarioId, CargaDocumentosPerfil.Gestor, CompaniaA), [a.Id, b.Id], TestContext.Current.CancellationToken);

        visibles.Select(v => v.Id).Should().Equal(a.Id);
        resolver.UltimoContexto!.TenantId.Should().Be(CompaniaA);
        resolver.UltimoContexto.UsuarioActualId.Should().Be(UsuarioId);
    }

    [Fact]
    public async Task SuperAdmin_con_compania_elegida_solo_ve_los_de_esa_compania()
    {
        var a = Tramite(CompaniaA, "001");
        var b = Tramite(CompaniaB, "002");
        var resolver = new ResolverFalso(ConsolidadoExportOrigin.Superadmin, a, b) { Filtra = false };
        var sut = Crear(resolver);

        var visibles = await sut.ResolverVisiblesAsync(
            CargaDocumentosPrincipal.DeUsuario(UsuarioId, CargaDocumentosPerfil.SuperAdmin, CompaniaA), [a.Id, b.Id], TestContext.Current.CancellationToken);

        visibles.Select(v => v.Id).Should().Equal(a.Id);
        resolver.UltimoContexto!.TenantId.Should().Be(CompaniaA);
    }

    [Fact]
    public async Task SuperAdmin_sin_compania_elegida_no_ve_ninguno_y_ni_consulta()
    {
        var a = Tramite(CompaniaA, "001");
        var resolver = new ResolverFalso(ConsolidadoExportOrigin.Superadmin, a);
        var sut = Crear(resolver);

        var visibles = await sut.ResolverVisiblesAsync(
            CargaDocumentosPrincipal.DeUsuario(UsuarioId, CargaDocumentosPerfil.SuperAdmin, tenantId: null), [a.Id], TestContext.Current.CancellationToken);

        visibles.Should().BeEmpty();
        resolver.Llamadas.Should().Be(0);
    }

    [Fact]
    public async Task OT_con_alcance_a_X_e_Y_solo_ve_X_e_Y_y_el_gestor_no_se_consulta()
    {
        var clienteX = Guid.NewGuid();
        var clienteY = Guid.NewGuid();
        var clienteZ = Guid.NewGuid();
        var otTenant = Guid.NewGuid();
        var otOffice = Guid.NewGuid();
        var x = Tramite(clienteX, "001");
        var y = Tramite(clienteY, "002");
        var z = Tramite(clienteZ, "003");

        // La bandeja del OT aplica el alcance de clientes del usuario: Z no sale de ella (un alcance restringido nunca amplía).
        var bandeja = new ResolverFalso(ConsolidadoExportOrigin.OtBandeja, x, y);
        var gestor = new ResolverFalso(ConsolidadoExportOrigin.Tramites, x, y, z);
        var sut = Crear(bandeja, gestor);

        var visibles = await sut.ResolverVisiblesAsync(
            CargaDocumentosPrincipal.DeUsuario(UsuarioId, CargaDocumentosPerfil.Ot, otTenant, otOffice),
            [x.Id, y.Id, z.Id], TestContext.Current.CancellationToken);

        visibles.Select(v => v.Id).Should().BeEquivalentTo([x.Id, y.Id]);
        bandeja.UltimoContexto!.TenantId.Should().Be(otTenant);
        bandeja.UltimoContexto.OtTransitOfficeId.Should().Be(otOffice);
        gestor.Llamadas.Should().Be(0);
    }

    [Fact]
    public async Task Canal_sin_alcance_resuelve_cero_visibles()
    {
        var a = Tramite(CompaniaA, "001");
        var resolver = new ResolverFalso(ConsolidadoExportOrigin.Tramites, a);
        var sut = Crear(resolver);
        var deOtroCanal = new CargaDocumentosPrincipal(
            "integracion", "credencial", "ict", null, CargaDocumentosPerfil.Gestor, CompaniaA);

        var visibles = await sut.ResolverVisiblesAsync(deOtroCanal, [a.Id], TestContext.Current.CancellationToken);

        visibles.Should().BeEmpty();
        resolver.Llamadas.Should().Be(0);
    }

    [Fact]
    public async Task Perfil_sin_resolver_registrado_falla_cerrado()
    {
        var a = Tramite(CompaniaA, "001");
        var sut = Crear(new ResolverFalso(ConsolidadoExportOrigin.Tramites, a));

        var visibles = await sut.ResolverVisiblesAsync(
            CargaDocumentosPrincipal.DeUsuario(UsuarioId, CargaDocumentosPerfil.Ot, Guid.NewGuid()), [a.Id], TestContext.Current.CancellationToken);

        visibles.Should().BeEmpty();
    }

    [Fact]
    public async Task Solo_devuelve_ids_pedidos_y_sin_repetir()
    {
        var a = Tramite(CompaniaA, "001");
        var otro = Tramite(CompaniaA, "002");
        var resolver = new ResolverFalso(ConsolidadoExportOrigin.Tramites, a, otro) { Filtra = false };
        var sut = Crear(resolver);

        var visibles = await sut.ResolverVisiblesAsync(
            CargaDocumentosPrincipal.DeUsuario(UsuarioId, CargaDocumentosPerfil.Gestor, CompaniaA), [a.Id, a.Id], TestContext.Current.CancellationToken);

        visibles.Select(v => v.Id).Should().Equal(a.Id);
    }
}
