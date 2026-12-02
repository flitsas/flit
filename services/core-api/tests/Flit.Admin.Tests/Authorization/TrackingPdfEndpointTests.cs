using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Flit.Api.Authorization;
using Flit.Infrastructure.Documents.Tracking;
using Flit.Modules.Platform.Domain.Access;
using Flit.Queries.Domain.Tenancy;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Authorization;

/// <summary>
/// Épica #14781 — alcance HTTP de <c>GET /api/v1/tramites/instances/{id}/tracking/pdf</c> y
/// <c>GET /api/v1/tramites/biometric-validations/{id}/audit/pdf</c>: otro tenant → 404 con el texto H-2, 200 con
/// <c>application/pdf</c> y nombre de archivo, 500 con el texto H-1 y, con la exigencia de familia activa, el 403 del
/// middleware. Host real sin PostgreSQL (patrón de <c>OtTrackingPdfEndpointTests</c>).
/// </summary>
public sealed class TrackingPdfEndpointTests : IClassFixture<TrackingPdfEndpointTests.TrackingFactory>
{
    private static readonly Guid TenantA = Guid.Parse("d2000000-0000-4000-8000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("d2000000-0000-4000-8000-0000000000b2");
    private static readonly Guid GestorId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private const string TextoH1 = "No se pudo generar el PDF del tracking: fallo al armar el archivo.";
    private const string TextoH2 = "No puedes descargar el tracking de este trámite: está fuera de tu alcance.";

    private readonly TrackingFactory _factory;

    public TrackingPdfEndpointTests(TrackingFactory factory)
    {
        _factory = factory;
        _factory.Reset();
    }

    private static string UrlTramite(Guid id) => $"/api/v1/tramites/instances/{id}/tracking/pdf";

    private static string UrlIdentidad(Guid id) => $"/api/v1/tramites/biometric-validations/{id}/audit/pdf";

    private ProcedureInstance Instancia(Guid id, Guid tenant) => new()
    {
        Id = id, TenantId = tenant, ReferenceNumber = "FT1-0000555", Plate = "ABC123", CreatedByUserId = GestorId,
        ProcedureType = new ProcedureType { Id = Guid.NewGuid(), Code = "MATRICULA_NUEVA", Name = "Matrícula", Family = "MATRICULAS" },
    };

    private void TramiteDelTenant(Guid id, Guid tenant)
    {
        // Solo el tenant dueño lo ve: cualquier otro recibe null (404 uniforme).
        _factory.Repo.GetByIdWithDetailsAsync(id, tenant, Arg.Any<CancellationToken>()).Returns(Instancia(id, tenant));
        _factory.Repo.GetStatusHistoryPageAsync(id, tenant, Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns((((IReadOnlyList<ProcedureInstanceStatusHistoryEntry>)
                [new ProcedureInstanceStatusHistoryEntry(Guid.NewGuid(), "borrador", "preparado", DateTimeOffset.UtcNow, GestorId, "Ana", null)]), 1));
        _factory.Repo.GetModificacionesPageAsync(id, tenant, Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns((((IReadOnlyList<ProcedureInstanceModificacionEntry>)[]), 0));
        _factory.Repo.GetUserDisplayNamesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string> { [GestorId] = "Ana" });
        _factory.Repo.GetTenantNamesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string> { [tenant] = "Empresa A" });
    }

    [Fact]
    public async Task Tramite_OtroTenant_404_ConElTextoH2()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        TramiteDelTenant(id, TenantB); // existe, pero en otra compañía

        var response = await Client(Token("AdminCompany", TenantA)).GetAsync(UrlTramite(id), ct);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        json.RootElement.GetProperty("detail").GetString().Should().Be(TextoH2);
    }

    [Fact]
    public async Task Tramite_SuperAdminSinHeaderDeTenant_400()
    {
        var ct = TestContext.Current.CancellationToken;

        // El SuperAdmin no trae el tenant del token: sin X-Tenant-Id el endpoint no sabe de qué compañía.
        var response = await Client(Token("SuperAdmin", TenantA)).GetAsync(UrlTramite(Guid.NewGuid()), ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Tramite_Propio_200_PdfConNombreDeArchivo()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        TramiteDelTenant(id, TenantA);

        var response = await Client(Token("AdminCompany", TenantA)).GetAsync(UrlTramite(id), ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        response.Content.Headers.ContentDisposition!.FileNameStar.Should().Be("tracking-FT1-0000555.pdf");
        (await response.Content.ReadAsByteArrayAsync(ct)).Take(4).Should().Equal(0x25, 0x50, 0x44, 0x46);
    }

    [Fact]
    public async Task Tramite_SuperAdminConHeader_200()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        TramiteDelTenant(id, TenantB);
        var client = Client(Token("SuperAdmin", TenantA));
        client.DefaultRequestHeaders.Add("X-Tenant-Id", TenantB.ToString());

        var response = await client.GetAsync(UrlTramite(id), ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
    }

    [Fact]
    public async Task Tramite_FalloDelGenerador_500_ConElTextoH1_SinDetalleInterno()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        TramiteDelTenant(id, TenantA);
        _factory.Generator = Substitute.For<ITrackingPdfGenerator>();
        _factory.Generator.Generate(Arg.Any<Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking.TrackingPdfContent>())
            .Returns(_ => throw new InvalidOperationException("detalle interno"));

        var response = await Client(Token("AdminCompany", TenantA)).GetAsync(UrlTramite(id), ct);

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var body = await response.Content.ReadAsStringAsync(ct);
        body.Should().Contain(TextoH1);
        body.Should().NotContain("detalle interno");
    }

    [Fact]
    public async Task Tramite_FalloDeLecturaDeDatos_500_ConElTextoH1()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        _factory.Repo.GetByIdWithDetailsAsync(id, TenantA, Arg.Any<CancellationToken>())
            .Returns<ProcedureInstance?>(_ => throw new InvalidOperationException("db caída"));

        var response = await Client(Token("AdminCompany", TenantA)).GetAsync(UrlTramite(id), ct);

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        (await response.Content.ReadAsStringAsync(ct)).Should().Contain(TextoH1).And.NotContain("db caída");
    }

    [Fact]
    public async Task Tramite_ConExigenciaDeFamiliaActiva_403DelMiddleware_YNoLlegaAlHandler()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        TramiteDelTenant(id, TenantA);
        _factory.Gate.IsActive.Returns(true);
        _factory.Gate.CanRead(Arg.Any<ProcedureFamily>()).Returns(false);
        _factory.FamilyLookup.GetFamilyAsync(id, Arg.Any<IReadOnlyCollection<Guid>?>(), Arg.Any<CancellationToken>())
            .Returns(ProcedureFamily.Matriculas);

        var response = await Client(Token("AdminCompany", TenantA)).GetAsync(UrlTramite(id), ct);

        // Con la exigencia activa, el middleware responde ANTES del handler: este es el 403 que se ve. La rama
        // FueraDeAlcance→403 del handler solo se alcanzaría con un gate que diga IsActive=false y CanRead=false,
        // combinación que el gate real no produce (y por eso el texto H-2 en 403 no es alcanzable en producción).
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        json.RootElement.GetProperty("detail").GetString().Should().Be("No tienes permiso para ver trámites de esta familia.");
        await _factory.Repo.DidNotReceiveWithAnyArgs().GetStatusHistoryPageAsync(default, default, default, default, default);
    }

    // ── Identidad ──

    private void ValidacionDelTenant(Guid validationId, Guid tenant)
    {
        _factory.Repo.GetBiometricByIdAsync(validationId, Arg.Any<CancellationToken>()).Returns(new ProcedureInstanceBiometricValidation
        {
            Id = validationId, TenantId = tenant, Name = "Carlos Comprador", DocumentNumber = "1010101010",
        });
        _factory.Repo.ListIdentityAuditByValidationAsync(validationId, Arg.Any<CancellationToken>())
            .Returns([new IdentityValidationAuditEvent { ValidationId = validationId, OccurredAt = DateTimeOffset.UtcNow, Stage = "send", Outcome = "ok" }]);
    }

    [Fact]
    public async Task Identidad_OtroTenant_404_ConElTextoH2()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        ValidacionDelTenant(id, TenantB);

        var response = await Client(Token("AdminCompany", TenantA, "tramites.read")).GetAsync(UrlIdentidad(id), ct);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        json.RootElement.GetProperty("detail").GetString().Should().Be(TextoH2);
    }

    [Fact]
    public async Task Identidad_SinPermisoDelModulo_403_IgualQueLaBitacoraJson()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        ValidacionDelTenant(id, TenantA);

        var response = await Client(Token("AdminCompany", TenantA)).GetAsync(UrlIdentidad(id), ct);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Identidad_Propia_200_PdfConNombreDeArchivo()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        ValidacionDelTenant(id, TenantA);

        var response = await Client(Token("AdminCompany", TenantA, "tramites.read")).GetAsync(UrlIdentidad(id), ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        response.Content.Headers.ContentDisposition!.FileNameStar.Should().Be($"trazabilidad-identidad-{id.ToString("N")[..8]}.pdf");
    }

    [Fact]
    public async Task Identidad_SinHeaderDeTenant_ParaSuperAdmin_400()
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await Client(Token("SuperAdmin", TenantA)).GetAsync(UrlIdentidad(Guid.NewGuid()), ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Identidad_FalloDelGenerador_500_ConElTextoH1()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        ValidacionDelTenant(id, TenantA);
        _factory.Generator = Substitute.For<ITrackingPdfGenerator>();
        _factory.Generator.Generate(Arg.Any<Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking.TrackingPdfContent>())
            .Returns(_ => throw new InvalidOperationException("detalle interno"));

        var response = await Client(Token("AdminCompany", TenantA, "tramites.read")).GetAsync(UrlIdentidad(id), ct);

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        (await response.Content.ReadAsStringAsync(ct)).Should().Contain(TextoH1).And.NotContain("detalle interno");
    }

    private HttpClient Client(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static string Token(string role, Guid tenantId, params string[] permisos) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://api.flit.co",
            Audience = "flit-api",
            Subject = new ClaimsIdentity(
                new[]
                {
                    new Claim("sub", GestorId.ToString()),
                    new Claim("role", role),
                    new Claim("tenant_id", tenantId.ToString()),
                }.Concat(permisos.Select(p => new Claim("permissions", p)))),
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('k', 64))), SecurityAlgorithms.HmacSha256),
        });

    private sealed class FixedSingleScopeResolver : ITenantScopeResolver
    {
        public Task<TenantScope> ResolveAsync(Guid tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(TenantScope.Single(tenantId));
    }

    public sealed class TrackingFactory : WebApplicationFactory<Program>
    {
        public IProcedureInstanceRepository Repo { get; private set; } = null!;
        public IProcedureFamilyPermissionGate Gate { get; private set; } = null!;
        public IProcedureInstanceFamilyLookup FamilyLookup { get; private set; } = null!;
        public ITrackingPdfGenerator Generator { get; set; } = null!;

        public TrackingFactory() => Reset();

        public void Reset()
        {
            Repo = Substitute.For<IProcedureInstanceRepository>();
            Gate = Substitute.For<IProcedureFamilyPermissionGate>();
            Gate.IsActive.Returns(false);
            Gate.CanRead(Arg.Any<ProcedureFamily>()).Returns(true);
            FamilyLookup = Substitute.For<IProcedureInstanceFamilyLookup>();
            Generator = new TrackingPdfGenerator();
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IProcedureInstanceRepository>();
                services.AddScoped(_ => Repo);
                services.RemoveAll<IProcedureFamilyPermissionGate>();
                services.AddScoped(_ => Gate);
                services.RemoveAll<IProcedureInstanceFamilyLookup>();
                services.AddScoped(_ => FamilyLookup);
                services.RemoveAll<ITrackingPdfGenerator>();
                services.AddScoped(_ => Generator);
                services.AddScoped<ITenantScopeResolver>(_ => new FixedSingleScopeResolver());
                services.RemoveAll<IReviewerDirectory>();
                services.AddScoped(_ => Substitute.For<IReviewerDirectory>());
                services.RemoveAll<ITransitOfficeTenantProbe>();
                services.AddScoped(_ => Substitute.For<ITransitOfficeTenantProbe>());
                services.RemoveAll<IProductAccessStore>();
                services.AddScoped(_ =>
                {
                    var store = Substitute.For<IProductAccessStore>();
                    store.GetTenantChainAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                        .Returns(ci => (IReadOnlyList<Guid>)[ci.ArgAt<Guid>(0)]);
                    store.GetTenantsWithProductEnabledAsync(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                        .Returns(ci => (IReadOnlySet<Guid>)ci.ArgAt<IReadOnlyList<Guid>>(0).ToHashSet());
                    return store;
                });
            });
        }
    }
}
