using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Flit.Admin.Application.Plataforma.Mandatos;
using Flit.Admin.Domain.Auditing;
using Flit.Admin.Domain.Common;
using Flit.Admin.Domain.Companies;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Domain.OtProfile;
using Flit.Admin.Domain.Plataforma.PersonaNatural;
using Flit.Api.Authorization;
using Flit.Infrastructure.Documents.Tracking;
using Flit.Modules.Platform.Domain.Access;
using Flit.Modules.Security.Domain.PermissionOverrides;
using Flit.Queries.Domain.Tenancy;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Authorization;

/// <summary>
/// Feature B (Oleada 2) — los PDF de auditorías de admin y de historiales de versiones: cada <c>/pdf</c> tiene EXACTAMENTE la
/// autorización de su pantalla (prueba de paridad sobre los metadatos de la ruta), el MISMO alcance (mismos 403/400/422 que la
/// pantalla), lee TODAS las páginas del mismo origen en orden ascendente, respeta el tope (H-1, sin PDF parcial), responde H-2
/// cuando el recurso no existe y nunca imprime IP completa, correos ni identificadores. Host real sin PostgreSQL.
/// </summary>
public sealed class TrackingDocumentoPdfOleada2Tests : IClassFixture<TrackingDocumentoPdfOleada2Tests.Anfitrion>
{
    private static readonly Guid TenantA = Guid.Parse("e4000000-0000-4000-8000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("e4000000-0000-4000-8000-0000000000b2");
    private static readonly Guid UsuarioId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid OperadorId = Guid.Parse("66666666-6666-6666-6666-666666666666");
    private static readonly Guid Organismo = Guid.Parse("e4000000-0000-4000-8000-0000000000c3");
    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 15, 0, 0, TimeSpan.Zero);

    private readonly Anfitrion _anfitrion;

    public TrackingDocumentoPdfOleada2Tests(Anfitrion anfitrion)
    {
        _anfitrion = anfitrion;
        _anfitrion.Reset();
    }

    // ── Paridad de autorización ──────────────────────────────────────────────

    public static TheoryData<string, string> Pares() => new()
    {
        { "/api/v1/superadmin/audit", "/api/v1/superadmin/audit/pdf" },
        { "/api/v1/admin/companies/{tenantId:guid}/audit-log", "/api/v1/admin/companies/{tenantId:guid}/audit-log/pdf" },
        { "/api/v1/admin/companies/{headTenantId:guid}/children/{childTenantId:guid}/audit-log", "/api/v1/admin/companies/{headTenantId:guid}/children/{childTenantId:guid}/audit-log/pdf" },
        { "/api/v1/security/permission-audit", "/api/v1/security/permission-audit/pdf" },
        { "/api/v1/admin/plataforma/persona-natural/tarifas/{id:guid}/historial", "/api/v1/admin/plataforma/persona-natural/tarifas/{id:guid}/historial/pdf" },
        { "/api/v1/admin/ot/portal-tarifas/{id:guid}/historial", "/api/v1/admin/ot/portal-tarifas/{id:guid}/historial/pdf" },
        { "/api/v1/admin/plataforma/persona-natural/contenido/versiones", "/api/v1/admin/plataforma/persona-natural/contenido/versiones/pdf" },
        { "/api/v1/admin/plataforma/mandatos/formatos/{code}", "/api/v1/admin/plataforma/mandatos/formatos/{code}/versions/pdf" },
        { "/api/v1/admin/ot/portal-cobro/caja-anulacion/historial", "/api/v1/admin/ot/portal-cobro/caja-anulacion/historial/pdf" },
    };

    private RouteEndpoint Ruta(string patron) =>
        _anfitrion.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == patron && e.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.HttpMethodMetadata>()!.HttpMethods.Contains("GET"));

    private static IEnumerable<string> Autorizacion(RouteEndpoint e) =>
        e.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => $"policy={a.Policy};roles={a.Roles};schemes={a.AuthenticationSchemes}")
            .Concat(e.Metadata.Where(m => m.GetType().Name.Contains("Permission", StringComparison.Ordinal) || m is IAuthorizationRequirementData)
                .Select(m => m.GetType().FullName + ":" + JsonSerializer.Serialize(m, m.GetType())))
            .OrderBy(x => x, StringComparer.Ordinal);

    [Theory]
    [MemberData(nameof(Pares))]
    public void CadaPdf_TieneExactamenteLaAutorizacionDeSuPantalla(string pantalla, string pdf)
    {
        var a = Autorizacion(Ruta(pantalla)).ToList();

        a.Should().NotBeEmpty();
        Autorizacion(Ruta(pdf)).Should().Equal(a);
    }

    [Fact]
    public void LaCajaDePlataformaNoTienePdf_SoloLaDelOt()
    {
        _anfitrion.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Should().NotContain(e => e.RoutePattern.RawText == "/api/v1/admin/plataforma/persona-natural/cobro/caja-anulacion/historial/pdf");
    }

    // ── Auditoría de usuario ─────────────────────────────────────────────────

    private void EventosDeUsuario(int total)
    {
        // La pantalla lee ChangedAt DESC: el repositorio entrega del más reciente al más antiguo, por páginas.
        var todos = Enumerable.Range(0, total)
            .Select(i => new AdminAuditLogEntry(
                Guid.NewGuid(), TenantA, "COMPANY", "users", "users", i % 2 == 0 ? "update" : "login", "success", null,
                OperadorId, "user", UsuarioId, "190.24.10.20", T0.AddMinutes(total - i), "Ana Admin", "ana.admin@empresa.com",
                "Carlos Usuario", null, "{\"correo\":\"carlos@empresa.com\"}", "{\"correo\":\"carlos.nuevo@empresa.com\"}"))
            .ToList();
        _anfitrion.AuditoriaAdmin.ListPagedAsync(Arg.Any<AdminAuditLogFilter>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                var f = ci.ArgAt<AdminAuditLogFilter>(0);
                return new PagedResult<AdminAuditLogEntry>(todos.Skip((f.Page - 1) * f.PageSize).Take(f.PageSize).ToList(), total);
            });
    }

    [Fact]
    public async Task Usuario_SuperAdmin_200_TodasLasPaginas_Ascendente_IpYCorreosEnmascarados()
    {
        var ct = TestContext.Current.CancellationToken;
        EventosDeUsuario(250);
        _anfitrion.GeneradorReal = false;

        var r = await Cliente(Token("SuperAdmin", TenantA)).GetAsync($"/api/v1/superadmin/audit/pdf?userId={UsuarioId}&module=users", ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(ct));
        r.Content.Headers.ContentDisposition!.FileNameStar.Should().Be($"auditoria-usuario-{UsuarioId}.pdf");
        var filtros = _anfitrion.AuditoriaAdmin.ReceivedCalls().Select(c => (AdminAuditLogFilter)c.GetArguments()[0]!).ToList();
        filtros.Select(f => f.Page).Should().Equal(1, 2, 3);
        filtros.Should().OnlyContain(f => f.UserId == UsuarioId && f.Module == "users");
        var d = _anfitrion.Capturados.Single();
        var tarjetas = ((SeccionLinea)d.Secciones.Single()).Tarjetas;
        tarjetas.Should().HaveCount(250);
        var textos = TodoElTexto(d);
        textos.Should().NotContain("190.24.10.20").And.NotContain("carlos@empresa.com").And.NotContain(UsuarioId.ToString());
        textos.Should().Contain("190.24.***.***").And.Contain("Correo actualizado", "carlos@ y carlos.nuevo@ se enmascaran igual");
        d.Ficha.Single(c => c.Etiqueta == "Usuario").Valor.Should().Be("Carlos Usuario");
        d.Ficha.Single(c => c.Etiqueta == "Módulo").Valor.Should().Be("Usuarios");
    }

    [Fact]
    public async Task Usuario_NoSuperAdmin_403_YNoLee()
    {
        var ct = TestContext.Current.CancellationToken;
        EventosDeUsuario(3);

        var r = await Cliente(Token("AdminCompany", TenantA)).GetAsync($"/api/v1/superadmin/audit/pdf?userId={UsuarioId}", ct);

        r.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await _anfitrion.AuditoriaAdmin.DidNotReceiveWithAnyArgs().ListPagedAsync(default!, default);
    }

    [Fact]
    public async Task Usuario_MasQueElTope_500_H1_SinPdfParcial()
    {
        var ct = TestContext.Current.CancellationToken;
        EventosDeUsuario(5001);

        var r = await Cliente(Token("SuperAdmin", TenantA)).GetAsync($"/api/v1/superadmin/audit/pdf?userId={UsuarioId}", ct);

        await Problema(r, HttpStatusCode.InternalServerError, "No se pudo generar el PDF de la auditoría del usuario: fallo al armar el archivo.", ct);
        _anfitrion.Capturados.Should().BeEmpty();
    }

    [Fact]
    public async Task Usuario_ElTotalCambiaMientrasSeLee_SeReintenta_YSiNoSeEstabiliza_H1()
    {
        var ct = TestContext.Current.CancellationToken;
        var llamada = 0;
        _anfitrion.AuditoriaAdmin.ListPagedAsync(Arg.Any<AdminAuditLogFilter>(), Arg.Any<CancellationToken>())
            .Returns(_ => new PagedResult<AdminAuditLogEntry>(
                Enumerable.Range(0, 100).Select(i => new AdminAuditLogEntry(Guid.NewGuid(), null, null, null, "users", "login", "success", null, null, null, null, null, T0)).ToList(),
                150 + Interlocked.Increment(ref llamada)));

        var r = await Cliente(Token("SuperAdmin", TenantA)).GetAsync("/api/v1/superadmin/audit/pdf", ct);

        await Problema(r, HttpStatusCode.InternalServerError, "No se pudo generar el PDF de la auditoría del usuario: fallo al armar el archivo.", ct);
        llamada.Should().Be(6, "3 intentos de 2 páginas cada uno");
    }

    [Fact]
    public async Task Usuario_SinEventos_200_ConElMensajeDeVacio()
    {
        var ct = TestContext.Current.CancellationToken;
        EventosDeUsuario(0);

        var r = await Cliente(Token("SuperAdmin", TenantA)).GetAsync($"/api/v1/superadmin/audit/pdf?userId={UsuarioId}", ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(ct));
        var linea = (SeccionLinea)_anfitrion.Capturados.Single().Secciones.Single();
        linea.Tarjetas.Should().BeEmpty();
        linea.Vacio.Should().Be("No hay eventos de auditoría registrados para este usuario.");
    }

    [Fact]
    public async Task Usuario_JustoEnElTope_200_ConLas5000()
    {
        var ct = TestContext.Current.CancellationToken;
        EventosDeUsuario(5000);
        _anfitrion.GeneradorReal = false;

        var r = await Cliente(Token("SuperAdmin", TenantA)).GetAsync($"/api/v1/superadmin/audit/pdf?userId={UsuarioId}", ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(ct));
        ((SeccionLinea)_anfitrion.Capturados.Single().Secciones.Single()).Tarjetas.Should().HaveCount(5000);
    }

    [Fact]
    public async Task Usuario_UltimaPaginaCortaConElMismoTotal_NoEntregaPdfParcial()
    {
        // El total dice 150 pero la página 2 llega con 10 (se borró algo entre el conteo y la lectura): H-1, nunca 110 filas.
        var ct = TestContext.Current.CancellationToken;
        _anfitrion.AuditoriaAdmin.ListPagedAsync(Arg.Any<AdminAuditLogFilter>(), Arg.Any<CancellationToken>())
            .Returns(ci => new PagedResult<AdminAuditLogEntry>(
                Enumerable.Range(0, ci.ArgAt<AdminAuditLogFilter>(0).Page == 1 ? 100 : 10)
                    .Select(_ => new AdminAuditLogEntry(Guid.NewGuid(), null, null, null, "users", "login", "success", null, null, null, null, null, T0)).ToList(),
                150));

        var r = await Cliente(Token("SuperAdmin", TenantA)).GetAsync("/api/v1/superadmin/audit/pdf", ct);

        await Problema(r, HttpStatusCode.InternalServerError, "No se pudo generar el PDF de la auditoría del usuario: fallo al armar el archivo.", ct);
        _anfitrion.Capturados.Should().BeEmpty();
    }

    // ── Historial de la compañía ─────────────────────────────────────────────

    private void CambiosDeCompania(Guid tenant, int total)
    {
        var todos = Enumerable.Range(0, total)
            .Select(i => new TenantAuditLogEntry(
                i % 3 == 0 ? "tenant_settings" : "tenant_whitelist_users",
                i % 3 == 0 ? "consultation_provider_config" : "email",
                i % 3 == 0 ? "{\"apiKey\":\"sk-123\"}" : "\"vieja@empresa.com\"",
                i % 3 == 0 ? "{\"apiKey\":\"sk-456\"}" : "\"nueva@empresa.com\"",
                OperadorId, T0.AddMinutes(total - i)))
            .ToList();
        _anfitrion.AuditoriaCompania.ListPagedAsync(tenant, Arg.Any<int>(), Arg.Any<int>(), Arg.Any<TenantAuditLogFilter?>(), Arg.Any<CancellationToken>())
            .Returns(ci => new PagedResult<TenantAuditLogEntry>(
                todos.Skip((ci.ArgAt<int>(1) - 1) * ci.ArgAt<int>(2)).Take(ci.ArgAt<int>(2)).ToList(), total));
    }

    [Fact]
    public async Task Compania_SuperAdmin_200_Ascendente_OperadorPorNombre_SinSecretosNiCorreos()
    {
        var ct = TestContext.Current.CancellationToken;
        CambiosDeCompania(TenantA, 130);
        _anfitrion.Nombres.GetUserDisplayNamesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string> { [OperadorId] = "Olga Operadora" });
        _anfitrion.Nombres.GetTenantNamesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string> { [TenantA] = "Empresa A S.A.S." });
        _anfitrion.GeneradorReal = false;

        var r = await Cliente(Token("SuperAdmin", TenantA)).GetAsync($"/api/v1/admin/companies/{TenantA}/audit-log/pdf?fechaDesde=2026-11-01", ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(ct));
        r.Content.Headers.ContentDisposition!.FileNameStar.Should().Be($"auditoria-compania-{TenantA}.pdf");
        var d = _anfitrion.Capturados.Single();
        var tarjetas = ((SeccionLinea)d.Secciones.Single()).Tarjetas;
        tarjetas.Should().HaveCount(130);
        tarjetas[0].Campos.Single(c => c.Etiqueta == "Fecha y hora").Valor.Should().Be("02/11/2026 10:01", "la más antigua primero");
        var textos = TodoElTexto(d);
        textos.Should().NotContain("sk-").And.NotContain("apiKey").And.NotContain("vieja@empresa.com").And.NotContain(OperadorId.ToString());
        textos.Should().Contain("Valor protegido").And.Contain("vi***@empresa.com").And.Contain("Olga Operadora");
        d.Ficha.Single(c => c.Etiqueta == "Compañía").Valor.Should().Be("Empresa A S.A.S.");
        d.Ficha.Single(c => c.Etiqueta == "Desde").Valor.Should().Be("01/11/2026");
    }

    [Fact]
    public async Task Compania_FiltrosInvalidos_ElMismo422DeLaPantalla()
    {
        var ct = TestContext.Current.CancellationToken;
        CambiosDeCompania(TenantA, 1);
        var cliente = Cliente(Token("SuperAdmin", TenantA));
        const string Query = "?fechaDesde=2026-11-10&fechaHasta=2026-11-01";

        var pantalla = await cliente.GetAsync($"/api/v1/admin/companies/{TenantA}/audit-log{Query}", ct);
        var pdf = await cliente.GetAsync($"/api/v1/admin/companies/{TenantA}/audit-log/pdf{Query}", ct);

        pantalla.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        pdf.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await pdf.Content.ReadAsStringAsync(ct)).Should().Be(await pantalla.Content.ReadAsStringAsync(ct));
    }

    [Fact]
    public async Task CompaniaHija_FueraDeLaRedDeLaCabeza_ElMismo403DeLaPantalla_YNoLee()
    {
        var ct = TestContext.Current.CancellationToken;
        CambiosDeCompania(TenantB, 2);
        var cliente = Cliente(Token("SuperAdmin", TenantA));
        var ruta = $"/api/v1/admin/companies/{TenantA}/children/{TenantB}/audit-log";

        var pantalla = await cliente.GetAsync(ruta, ct);
        var pdf = await cliente.GetAsync(ruta + "/pdf", ct);

        pantalla.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        pdf.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await pdf.Content.ReadAsStringAsync(ct)).Should().Be(await pantalla.Content.ReadAsStringAsync(ct));
        await _anfitrion.AuditoriaCompania.DidNotReceiveWithAnyArgs().ListPagedAsync(default, default, default, default, default);
    }

    [Fact]
    public async Task Compania_MasQueElTope_H1()
    {
        var ct = TestContext.Current.CancellationToken;
        CambiosDeCompania(TenantA, 5001);

        var r = await Cliente(Token("SuperAdmin", TenantA)).GetAsync($"/api/v1/admin/companies/{TenantA}/audit-log/pdf", ct);

        await Problema(r, HttpStatusCode.InternalServerError, "No se pudo generar el PDF del historial de la compañía: fallo al armar el archivo.", ct);
    }

    [Fact]
    public async Task CompaniaHija_DentroDeLaRed_200_ConLosCambiosDeLaHija()
    {
        var ct = TestContext.Current.CancellationToken;
        CambiosDeCompania(TenantB, 4);
        _anfitrion.Jerarquia.GetHierarchyInfoAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(ci =>
            ci.ArgAt<Guid>(0) == TenantA
                ? new CompanyHierarchyInfo(TenantA, "COMPANY", true, null)
                : new CompanyHierarchyInfo(TenantB, "COMPANY", false, TenantA));
        _anfitrion.GeneradorReal = false;

        var r = await Cliente(Token("SuperAdmin", TenantA)).GetAsync($"/api/v1/admin/companies/{TenantA}/children/{TenantB}/audit-log/pdf", ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(ct));
        r.Content.Headers.ContentDisposition!.FileNameStar.Should().Be($"auditoria-compania-{TenantB}.pdf");
        ((SeccionLinea)_anfitrion.Capturados.Single().Secciones.Single()).Tarjetas.Should().HaveCount(4);
        await _anfitrion.AuditoriaCompania.Received().ListPagedAsync(TenantB, Arg.Any<int>(), Arg.Any<int>(), Arg.Any<TenantAuditLogFilter?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Compania_NoSuperAdmin_403()
    {
        var ct = TestContext.Current.CancellationToken;

        var r = await Cliente(Token("AdminCompany", TenantA)).GetAsync($"/api/v1/admin/companies/{TenantA}/audit-log/pdf", ct);

        r.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ── Auditoría de permisos ────────────────────────────────────────────────

    private void RegistrosDePermisos(int total)
    {
        var todos = Enumerable.Range(0, total).Select(i => new PermissionAuditRecord(
            Guid.NewGuid(), TenantA, "Empresa A S.A.S.", OperadorId, null, "olga.op@empresa.com", UsuarioId, "Carlos Usuario", "carlos@empresa.com",
            "tramites", "tramites", "tramites.read", i % 2 == 0 ? "GRANT" : "CLIENT_SCOPE_CHANGED", "OK",
            i % 2 == 0 ? null : "TODOS>ESPECIFICOS:3", null, i % 2 == 0 ? "allow" : null, null, T0.AddMinutes(total - i), "Ver trámites", "Trámites"))
            .ToList();
        _anfitrion.Permisos.QueryAsync(Arg.Any<PermissionAuditFilter>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                var f = ci.ArgAt<PermissionAuditFilter>(0);
                return new PermissionAuditPage(todos.Skip((f.Page - 1) * f.PageSize).Take(f.PageSize).ToList(), total, f.Page, f.PageSize);
            });
    }

    [Fact]
    public async Task Permisos_AdminDeCompania_SoloSuCompania_TodasLasPaginas_SinCodigosNiCorreos()
    {
        var ct = TestContext.Current.CancellationToken;
        RegistrosDePermisos(450);
        _anfitrion.GeneradorReal = false;

        var r = await Cliente(Token("AdminCompany", TenantA)).GetAsync($"/api/v1/security/permission-audit/pdf?userId={UsuarioId}", ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(ct));
        r.Content.Headers.ContentDisposition!.FileNameStar.Should().Be($"auditoria-permisos-{UsuarioId}.pdf");
        var filtros = _anfitrion.Permisos.ReceivedCalls().Select(c => (PermissionAuditFilter)c.GetArguments()[0]!).ToList();
        filtros.Select(f => f.Page).Should().Equal(1, 2, 3);
        filtros.Should().OnlyContain(f => f.TenantId == TenantA && f.UserId == UsuarioId);
        var tabla = (SeccionTabla)_anfitrion.Capturados.Single().Secciones.Single();
        tabla.Filas.Should().HaveCount(450);
        tabla.Columnas.Select(c => c.Encabezado).Should().NotContain("Compañía");
        var textos = TodoElTexto(_anfitrion.Capturados.Single());
        textos.Should().NotContain("TODOS>ESPECIFICOS").And.NotContain("olga.op@empresa.com").And.NotContain("tramites.read").And.NotContain("Rechazado");
        textos.Should().Contain("Cambió los clientes visibles · Aplicado").And.Contain("ol***@empresa.com");
    }

    [Fact]
    public async Task Permisos_SuperAdmin_TodasLasCompanias_ConColumnaCompania_YTope()
    {
        var ct = TestContext.Current.CancellationToken;
        RegistrosDePermisos(3);
        _anfitrion.GeneradorReal = false;
        var sa = Cliente(Token("SuperAdmin", TenantA));

        var r = await sa.GetAsync("/api/v1/security/permission-audit/pdf", ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(ct));
        r.Content.Headers.ContentDisposition!.FileNameStar.Should().Be("auditoria-permisos.pdf");
        ((PermissionAuditFilter)_anfitrion.Permisos.ReceivedCalls().First().GetArguments()[0]!).TenantId.Should().BeNull("el Super Admin ve todas, como en la pantalla");
        ((SeccionTabla)_anfitrion.Capturados.Single().Secciones.Single()).Columnas.Select(c => c.Encabezado).Should().Contain("Compañía");

        RegistrosDePermisos(5001);
        await Problema(await sa.GetAsync("/api/v1/security/permission-audit/pdf", ct), HttpStatusCode.InternalServerError,
            "No se pudo generar el PDF de la auditoría de permisos: fallo al armar el archivo.", ct);
    }

    [Fact]
    public async Task Permisos_OtraCompania_ElMismo403OutOfScopeDeLaPantalla()
    {
        var ct = TestContext.Current.CancellationToken;
        RegistrosDePermisos(2);
        var cliente = Cliente(Token("AdminCompany", TenantA));

        var pantalla = await cliente.GetAsync($"/api/v1/security/permission-audit?tenantId={TenantB}", ct);
        var pdf = await cliente.GetAsync($"/api/v1/security/permission-audit/pdf?tenantId={TenantB}", ct);

        pantalla.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        pdf.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await pdf.Content.ReadAsStringAsync(ct)).Should().Be(await pantalla.Content.ReadAsStringAsync(ct));
        await _anfitrion.Permisos.DidNotReceiveWithAnyArgs().QueryAsync(default!, default);
    }

    // ── Tarifas ──────────────────────────────────────────────────────────────

    private static TarifaPnView Tarifa(Guid id, int dias, Guid? organismo, string? autor = "Ana Admin") => new(
        id, "DERECHOS_TRANSITO", Guid.NewGuid(), "TRASPASO", "Traspaso", organismo, "05001", "Medellín", 125000 + dias,
        DateOnly.FromDateTime(T0.UtcDateTime).AddDays(dias), null, "vigente", T0.AddDays(dias), Guid.NewGuid(), null, null, autor);

    [Fact]
    public async Task TarifaPn_Inexistente_404_H2_YExistente_200_Ascendente()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        _anfitrion.Tarifas.HistorialAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((IReadOnlyList<TarifaPnView>?)null);
        _anfitrion.Tarifas.HistorialAsync(id, Arg.Any<CancellationToken>()).Returns([Tarifa(id, 30, null), Tarifa(Guid.NewGuid(), 0, null)]);
        _anfitrion.GeneradorReal = false;
        var cliente = Cliente(Token("SuperAdmin", TenantA));

        var nada = await cliente.GetAsync($"/api/v1/admin/plataforma/persona-natural/tarifas/{Guid.NewGuid()}/historial/pdf", ct);
        var ok = await cliente.GetAsync($"/api/v1/admin/plataforma/persona-natural/tarifas/{id}/historial/pdf", ct);

        await Problema(nada, HttpStatusCode.NotFound, "No puedes descargar el historial de esta tarifa: está fuera de tu alcance.", ct);
        ok.StatusCode.Should().Be(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync(ct));
        ok.Content.Headers.ContentDisposition!.FileNameStar.Should().Be($"historial-tarifa-{id}.pdf");
        var tabla = (SeccionTabla)_anfitrion.Capturados.Single().Secciones.Single();
        tabla.Filas.Select(f => f[0]).Should().Equal("02/11/2026", "02/12/2026");
        tabla.Filas[0][2].Should().Be("$ 125.000");
    }

    [Fact]
    public async Task TarifaOt_AdminDeOtroOrganismo_ElMismo403DeLaPantalla_YSuperAdminSinOrganismo_ElMismo400()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        _anfitrion.Perfiles.GetByTenantAsync(TenantA, Arg.Any<CancellationToken>()).Returns(new Flit.Admin.Domain.OtProfile.OtProfile { TenantId = TenantA, TransitOfficeId = Organismo });
        var ot = Cliente(Token("ot_admin", TenantA));
        var sa = Cliente(Token("SuperAdmin", TenantA));
        var otro = Guid.NewGuid();

        foreach (var (cliente, query) in new[] { (ot, $"?transitOfficeId={otro}"), (sa, "") })
        {
            var pantalla = await cliente.GetAsync($"/api/v1/admin/ot/portal-tarifas/{id}/historial{query}", ct);
            var pdf = await cliente.GetAsync($"/api/v1/admin/ot/portal-tarifas/{id}/historial/pdf{query}", ct);
            pdf.StatusCode.Should().Be(pantalla.StatusCode);
            pdf.StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.BadRequest);
            (await pdf.Content.ReadAsStringAsync(ct)).Should().Be(await pantalla.Content.ReadAsStringAsync(ct));
        }
    }

    [Fact]
    public async Task TarifaOt_AdminDelOrganismo_200_ConLaMismaProteccionDeAutorQueLaPantalla()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        _anfitrion.Perfiles.GetByTenantAsync(TenantA, Arg.Any<CancellationToken>()).Returns(new Flit.Admin.Domain.OtProfile.OtProfile { TenantId = TenantA, TransitOfficeId = Organismo });
        _anfitrion.Tarifas.ObtenerAsync(id, Arg.Any<CancellationToken>()).Returns(Tarifa(id, 0, null, "Persona De FLIT"));
        _anfitrion.Tarifas.HistorialAsync(id, Arg.Any<CancellationToken>()).Returns([Tarifa(id, 0, null, "Persona De FLIT")]);
        _anfitrion.GeneradorReal = false;

        var r = await Cliente(Token("ot_admin", TenantA)).GetAsync($"/api/v1/admin/ot/portal-tarifas/{id}/historial/pdf", ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(ct));
        r.Content.Headers.ContentDisposition!.FileNameStar.Should().Be($"historial-tarifa-{id}.pdf");
        TodoElTexto(_anfitrion.Capturados.Single()).Should().NotContain("Persona De FLIT", "un valor general no revela a la persona (Ley 1581), igual que la pantalla");
    }

    // ── Contenido, formato de mandato y caja ─────────────────────────────────

    [Fact]
    public async Task ContenidoPn_200_Ascendente()
    {
        var ct = TestContext.Current.CancellationToken;
        _anfitrion.Contenido.ListarVersionesAsync(Arg.Any<CancellationToken>())
            .Returns([new ResumenVersionContenidoPn(3, T0.AddDays(2), OperadorId, 5, 2), new ResumenVersionContenidoPn(1, T0, null, 3, 1)]);
        _anfitrion.GeneradorReal = false;

        var r = await Cliente(Token("SuperAdmin", TenantA)).GetAsync("/api/v1/admin/plataforma/persona-natural/contenido/versiones/pdf", ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(ct));
        r.Content.Headers.ContentDisposition!.FileNameStar.Should().Be("versiones-contenido-pn.pdf");
        ((SeccionTabla)_anfitrion.Capturados.Single().Secciones.Single()).Filas.Select(f => f[0]).Should().Equal("1", "3");
    }

    [Fact]
    public async Task FormatoMandato_Inexistente_404_H2_YExistente_SinHuellaNiTextoNiIds()
    {
        var ct = TestContext.Current.CancellationToken;
        _anfitrion.Formatos.GetAsync("MANDATO_GENERAL", Arg.Any<CancellationToken>()).Returns(new MandateFormatDetailView(
            new MandateFormatView("MANDATO_GENERAL", "Mandato general", "fixed", null, true, 2, 4, T0),
            "TEXTO SECRETO DE LA PLANTILLA",
            [new MandateFormatVersionInfo(2, "abc123sha", T0.AddDays(1), OperadorId), new MandateFormatVersionInfo(1, "def456sha", T0, null)]));
        _anfitrion.Nombres.GetUserDisplayNamesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string> { [OperadorId] = "Olga Operadora" });
        _anfitrion.GeneradorReal = false;
        var cliente = Cliente(Token("SuperAdmin", TenantA));

        var nada = await cliente.GetAsync("/api/v1/admin/plataforma/mandatos/formatos/NO_EXISTE/versions/pdf", ct);
        var ok = await cliente.GetAsync("/api/v1/admin/plataforma/mandatos/formatos/MANDATO_GENERAL/versions/pdf", ct);

        await Problema(nada, HttpStatusCode.NotFound, "No puedes descargar las versiones de este formato de mandato: está fuera de tu alcance.", ct);
        ok.StatusCode.Should().Be(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync(ct));
        ok.Content.Headers.ContentDisposition!.FileNameStar.Should().Be("versiones-formato-mandato-MANDATO_GENERAL.pdf");
        var d = _anfitrion.Capturados.Single();
        ((SeccionTabla)d.Secciones.Single()).Filas.Select(f => string.Join("|", f)).Should().Equal(
            "v1|Sistema|02/11/2026 10:00", "v2|Olga Operadora|03/11/2026 10:00");
        TodoElTexto(d).Should().NotContain("sha").And.NotContain("TEXTO SECRETO").And.NotContain(OperadorId.ToString());
    }

    [Fact]
    public async Task Caja_SuperAdminSinOrganismo_ElMismo400_YConOrganismo_200_ConNotaDeLosUltimos50()
    {
        var ct = TestContext.Current.CancellationToken;
        _anfitrion.Caja.HistorialAsync(Organismo, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Enumerable.Range(0, 50).Select(i => new CambioVentanaAnulacionView(i, i + 5, "Ana Caja", T0.AddMinutes(-i))).ToList());
        _anfitrion.GeneradorReal = false;
        var cliente = Cliente(Token("SuperAdmin", TenantA));

        var pantalla = await cliente.GetAsync("/api/v1/admin/ot/portal-cobro/caja-anulacion/historial", ct);
        var pdf400 = await cliente.GetAsync("/api/v1/admin/ot/portal-cobro/caja-anulacion/historial/pdf", ct);
        var ok = await cliente.GetAsync($"/api/v1/admin/ot/portal-cobro/caja-anulacion/historial/pdf?transitOfficeId={Organismo}", ct);

        pdf400.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await pdf400.Content.ReadAsStringAsync(ct)).Should().Be(await pantalla.Content.ReadAsStringAsync(ct));
        ok.StatusCode.Should().Be(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync(ct));
        ok.Content.Headers.ContentDisposition!.FileNameStar.Should().Be("historial-anulacion-caja.pdf");
        var tabla = (SeccionTabla)_anfitrion.Capturados.Single().Secciones.Single();
        tabla.Filas.Should().HaveCount(50);
        tabla.Filas[0][2].Should().Be("49", "el más antiguo primero");
        tabla.Nota.Should().Be("Se muestran los últimos 50 cambios, los mismos de la pantalla.");
    }

    [Fact]
    public async Task FalloDelGenerador_500_H1_SinDetalleInterno()
    {
        var ct = TestContext.Current.CancellationToken;
        _anfitrion.Contenido.ListarVersionesAsync(Arg.Any<CancellationToken>()).Returns([new ResumenVersionContenidoPn(1, T0, null, 1, 1)]);
        _anfitrion.Falla = true;

        var r = await Cliente(Token("SuperAdmin", TenantA)).GetAsync("/api/v1/admin/plataforma/persona-natural/contenido/versiones/pdf", ct);

        (await Problema(r, HttpStatusCode.InternalServerError, "No se pudo generar el PDF de las publicaciones del contenido: fallo al armar el archivo.", ct))
            .Should().NotContain("detalle interno");
    }

    [Fact]
    public async Task FalloDeLectura_500_H1_SinDetalleInterno()
    {
        var ct = TestContext.Current.CancellationToken;
        _anfitrion.Formatos.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns<MandateFormatDetailView?>(_ => throw new InvalidOperationException("db caída"));

        var r = await Cliente(Token("SuperAdmin", TenantA)).GetAsync("/api/v1/admin/plataforma/mandatos/formatos/MANDATO_GENERAL/versions/pdf", ct);

        (await Problema(r, HttpStatusCode.InternalServerError, "No se pudo generar el PDF de las versiones del formato de mandato: fallo al armar el archivo.", ct))
            .Should().NotContain("db caída");
    }

    // ── Utilidades ───────────────────────────────────────────────────────────

    private static string TodoElTexto(TrackingDocumento d) =>
        string.Join("\n", new[] { d.Modulo, d.Titulo, d.Referencia }
            .Concat(d.Ficha.SelectMany(c => new[] { c.Etiqueta, c.Valor }))
            .Concat(d.Secciones.SelectMany(s => s switch
            {
                SeccionLinea l => l.Tarjetas.SelectMany(t => new[] { t.Titulo, t.Marca ?? "" }.Concat(t.Campos.SelectMany(c => new[] { c.Etiqueta, c.Valor }))),
                SeccionTabla t => t.Columnas.Select(c => c.Encabezado).Concat(t.Filas.SelectMany(f => f)),
                _ => [],
            })));

    private static async Task<string> Problema(HttpResponseMessage r, HttpStatusCode status, string detalle, CancellationToken ct)
    {
        var body = await r.Content.ReadAsStringAsync(ct);
        r.StatusCode.Should().Be(status, body);
        using var json = JsonDocument.Parse(body);
        json.RootElement.GetProperty("detail").GetString().Should().Be(detalle);
        return body;
    }

    private HttpClient Cliente(string token)
    {
        var c = _anfitrion.CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    private static string Token(string rol, Guid? tenant)
    {
        var claims = new List<Claim> { new("sub", UsuarioId.ToString()), new("role", rol), new("role_code", rol) };
        if (tenant is { } t)
            claims.Add(new Claim("tenant_id", t.ToString()));
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://api.flit.co",
            Audience = "flit-api",
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('k', 64))), SecurityAlgorithms.HmacSha256),
        });
    }

    private sealed class AlcanceFijo : ITenantScopeResolver
    {
        public Task<TenantScope> ResolveAsync(Guid tenantId, CancellationToken cancellationToken = default) => Task.FromResult(TenantScope.Single(tenantId));
    }

    private sealed class GeneradorEspia(Anfitrion anfitrion) : ITrackingDocumentoPdfGenerator
    {
        public byte[] Generate(TrackingDocumento documento, DateTimeOffset generado)
        {
            if (anfitrion.Falla)
                throw new InvalidOperationException("detalle interno");
            anfitrion.Capturados.Add(documento);
            return anfitrion.GeneradorReal ? new TrackingDocumentoPdfGenerator().Generate(documento, generado) : "%PDF-1.4\n%%EOF"u8.ToArray();
        }
    }

    public sealed class Anfitrion : WebApplicationFactory<Program>
    {
        public IAdminAuditLogRepository AuditoriaAdmin { get; private set; } = null!;
        public ITenantAuditLogRepository AuditoriaCompania { get; private set; } = null!;
        public IPermissionAuditReader Permisos { get; private set; } = null!;
        public IPersonaNaturalTarifaRepository Tarifas { get; private set; } = null!;
        public IPersonaNaturalContenidoRepository Contenido { get; private set; } = null!;
        public IPersonaNaturalCajaAnulacionRepository Caja { get; private set; } = null!;
        public IMandateFormatAdminService Formatos { get; private set; } = null!;
        public IOtProfileRepository Perfiles { get; private set; } = null!;
        public ICompanyHierarchyRepository Jerarquia { get; private set; } = null!;
        public IProcedureInstanceRepository Nombres { get; private set; } = null!;
        internal List<TrackingDocumento> Capturados { get; } = [];
        public bool Falla { get; set; }
        public bool GeneradorReal { get; set; } = true;

        public Anfitrion() => Reset();

        public void Reset()
        {
            AuditoriaAdmin = Substitute.For<IAdminAuditLogRepository>();
            AuditoriaCompania = Substitute.For<ITenantAuditLogRepository>();
            Permisos = Substitute.For<IPermissionAuditReader>();
            Tarifas = Substitute.For<IPersonaNaturalTarifaRepository>();
            Contenido = Substitute.For<IPersonaNaturalContenidoRepository>();
            Caja = Substitute.For<IPersonaNaturalCajaAnulacionRepository>();
            Formatos = Substitute.For<IMandateFormatAdminService>();
            Perfiles = Substitute.For<IOtProfileRepository>();
            Jerarquia = Substitute.For<ICompanyHierarchyRepository>();
            Nombres = Substitute.For<IProcedureInstanceRepository>();
            Nombres.GetUserDisplayNamesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns(new Dictionary<Guid, string>());
            Nombres.GetTenantNamesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns(new Dictionary<Guid, string>());
            Capturados.Clear();
            Falla = false;
            GeneradorReal = true;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.ConfigureTestServices(s =>
            {
                s.RemoveAll<IAdminAuditLogRepository>();
                s.AddScoped(_ => AuditoriaAdmin);
                s.RemoveAll<ITenantAuditLogRepository>();
                s.AddScoped(_ => AuditoriaCompania);
                s.RemoveAll<IPermissionAuditReader>();
                s.AddScoped(_ => Permisos);
                s.RemoveAll<IPersonaNaturalTarifaRepository>();
                s.AddScoped(_ => Tarifas);
                s.RemoveAll<IPersonaNaturalContenidoRepository>();
                s.AddScoped(_ => Contenido);
                s.RemoveAll<IPersonaNaturalCajaAnulacionRepository>();
                s.AddScoped(_ => Caja);
                s.RemoveAll<IMandateFormatAdminService>();
                s.AddScoped(_ => Formatos);
                s.RemoveAll<IOtProfileRepository>();
                s.AddScoped(_ => Perfiles);
                s.RemoveAll<ICompanyHierarchyRepository>();
                s.AddScoped(_ => Jerarquia);
                s.RemoveAll<IProcedureInstanceRepository>();
                s.AddScoped(_ => Nombres);
                s.RemoveAll<ITrackingDocumentoPdfGenerator>();
                s.AddSingleton<ITrackingDocumentoPdfGenerator>(_ => new GeneradorEspia(this));
                s.AddScoped<ITenantScopeResolver>(_ => new AlcanceFijo());
                s.RemoveAll<IReviewerDirectory>();
                s.AddScoped(_ => Substitute.For<IReviewerDirectory>());
                s.RemoveAll<ITransitOfficeTenantProbe>();
                s.AddScoped(_ => Substitute.For<ITransitOfficeTenantProbe>());
                s.RemoveAll<IProductAccessStore>();
                s.AddScoped(_ =>
                {
                    var store = Substitute.For<IProductAccessStore>();
                    store.GetTenantChainAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(ci => (IReadOnlyList<Guid>)[ci.ArgAt<Guid>(0)]);
                    store.GetTenantsWithProductEnabledAsync(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                        .Returns(ci => (IReadOnlySet<Guid>)ci.ArgAt<IReadOnlyList<Guid>>(0).ToHashSet());
                    return store;
                });
            });
        }
    }
}
