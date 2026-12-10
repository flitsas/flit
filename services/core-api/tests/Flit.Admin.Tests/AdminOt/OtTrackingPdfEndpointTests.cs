using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Infrastructure.Documents.Tracking;
using Flit.Modules.Platform.Domain.Access;
using Flit.Queries.Domain.Tenancy;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking;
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

namespace Flit.Admin.Tests.AdminOt;

/// <summary>
/// Épica #14781 — alcance HTTP de <c>GET /api/v1/admin/ot/client-procedures/{id}/tracking/pdf</c>: el mismo del
/// detalle (grant vigente + organismo), con el texto exacto del contrato fuera de alcance, y H-1 si el PDF falla.
/// Host real sin PostgreSQL (patrón de <c>ConsolidadoMaestroOtEndpointCharacterizationTests</c>).
/// </summary>
public sealed class OtTrackingPdfEndpointTests : IClassFixture<OtTrackingPdfEndpointTests.TrackingFactory>
{
    private static readonly Guid TenantOt = Guid.Parse("d1000000-0000-4000-8000-0000000000a1");
    private static readonly Guid TenantSuperAdmin = Guid.Parse("d1000000-0000-4000-8000-0000000000c3");
    private static readonly Guid Organismo = Guid.Parse("d1000000-0000-4000-8000-0000000000e5");
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 15, 0, 0, TimeSpan.Zero);

    private readonly TrackingFactory _factory;

    public OtTrackingPdfEndpointTests(TrackingFactory factory)
    {
        _factory = factory;
        _factory.Reset();
    }

    [Fact]
    public async Task OtraCompaniaOOrganismo_404_ConElTextoExactoDelContrato()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        _factory.OtRepo.GetByIdAsync(TenantOt, id, null, Arg.Any<CancellationToken>()).Returns((OtClientProcedure?)null);

        var response = await ClientFor(Token("ot_admin", TenantOt)).GetAsync(Url(id), ct);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        json.RootElement.GetProperty("detail").GetString()
            .Should().Be("No puedes descargar el tracking de este trámite: está fuera de tu alcance.");
        _factory.Generator.DidNotReceiveWithAnyArgs().Generate(default!);
    }

    [Fact]
    public async Task OtConGrant_200_PdfConNombreDeArchivoYFilasAscendentes()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        _factory.OtRepo.GetByIdAsync(TenantOt, id, null, Arg.Any<CancellationToken>()).Returns(Procedure(id));
        _factory.Generator.Generate(Arg.Any<TrackingPdfContent>()).Returns([0x25, 0x50, 0x44, 0x46]);

        var response = await ClientFor(Token("ot_admin", TenantOt)).GetAsync(Url(id), ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        response.Content.Headers.ContentDisposition!.FileNameStar.Should().Be("tracking-FT1-0000123.pdf");
        var content = _factory.Generator.ReceivedCalls().Single().GetArguments()[0].Should().BeOfType<TrackingPdfContent>().Subject;
        content.Header.Radicado.Should().Be("FT1-0000123");
        content.Rows.Select(r => r.Fecha).Should().BeInAscendingOrder();
    }

    [Fact]
    public async Task SuperAdminConOrganismo_200_ConElOverrideDelCatalogo()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        _factory.Catalog.Exists(Organismo).Returns(true);
        _factory.OtRepo.GetByIdAsync(TenantSuperAdmin, id, Organismo, Arg.Any<CancellationToken>()).Returns(Procedure(id));
        _factory.Generator.Generate(Arg.Any<TrackingPdfContent>()).Returns([0x25, 0x50, 0x44, 0x46]);

        var response = await ClientFor(Token("SuperAdmin", TenantSuperAdmin)).GetAsync($"{Url(id)}?transitOfficeId={Organismo}", ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        await _factory.OtRepo.Received(1).GetByIdAsync(TenantSuperAdmin, id, Organismo, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OtConOverrideDeOrganismo_LoIgnora_Y404SiNoEsSuyo()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        _factory.OtRepo.GetByIdAsync(TenantOt, id, null, Arg.Any<CancellationToken>()).Returns((OtClientProcedure?)null);

        var response = await ClientFor(Token("ot_admin", TenantOt)).GetAsync($"{Url(id)}?transitOfficeId={Organismo}", ct);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        await _factory.OtRepo.Received(1).GetByIdAsync(TenantOt, id, null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FalloDelGenerador_500_ConElTextoH1_YSinArchivo()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        _factory.OtRepo.GetByIdAsync(TenantOt, id, null, Arg.Any<CancellationToken>()).Returns(Procedure(id));
        _factory.Generator.Generate(Arg.Any<TrackingPdfContent>()).Returns(_ => throw new InvalidOperationException("secreto interno"));

        var response = await ClientFor(Token("ot_admin", TenantOt)).GetAsync(Url(id), ct);

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var body = await response.Content.ReadAsStringAsync(ct);
        body.Should().Contain("No se pudo generar el PDF del tracking: fallo al armar el archivo.");
        body.Should().NotContain("secreto interno");
        response.Content.Headers.ContentType!.MediaType.Should().NotBe("application/pdf");
    }

    [Fact]
    public async Task SinSesion_401()
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await _factory.CreateClient().GetAsync(Url(Guid.NewGuid()), ct);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private static OtClientProcedure Procedure(Guid id) => new()
    {
        Id = id,
        ReferenceNumber = "FT1-0000123",
        ClientTenantName = "Empresa Uno",
        Placa = "ABC123",
        TransitOfficeId = Organismo,
        StatusHistory =
        [
            new OtClientProcedureStatusHistory { FromStatus = "entregado", ToStatus = "aprobado", ChangedAt = T0.AddMinutes(9), ChangedByName = "Beto" },
            new OtClientProcedureStatusHistory { FromStatus = "preparado", ToStatus = "entregado", ChangedAt = T0.AddMinutes(1), ChangedByName = "Ana" },
        ],
    };

    private HttpClient ClientFor(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static string Url(Guid id) => $"/api/v1/admin/ot/client-procedures/{id}/tracking/pdf";

    private static string Token(string role, Guid tenantId) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://api.flit.co",
            Audience = "flit-api",
            Subject = new ClaimsIdentity(
            [
                new Claim("sub", "33333333-3333-3333-3333-333333333333"),
                new Claim("role", role),
                new Claim("tenant_id", tenantId.ToString()),
            ]),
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
        public IOtClientProcedureRepository OtRepo { get; private set; } = null!;
        public ITransitOfficeCatalog Catalog { get; private set; } = null!;
        public ITrackingPdfGenerator Generator { get; private set; } = null!;

        public TrackingFactory() => Reset();

        public void Reset()
        {
            OtRepo = Substitute.For<IOtClientProcedureRepository>();
            Catalog = Substitute.For<ITransitOfficeCatalog>();
            Generator = Substitute.For<ITrackingPdfGenerator>();
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IOtClientProcedureRepository>();
                services.AddScoped(_ => OtRepo);
                services.RemoveAll<ITransitOfficeCatalog>();
                services.AddScoped(_ => Catalog);
                services.RemoveAll<ITrackingPdfGenerator>();
                services.AddScoped(_ => Generator);
                services.AddScoped<ITenantScopeResolver>(_ => new FixedSingleScopeResolver());
                // Sin PostgreSQL: el middleware de producto lee la cadena de empresas y los productos encendidos.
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
