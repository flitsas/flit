using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Api.Identity;
using Flit.Modules.Platform.Domain.Access;
using Flit.Queries.Domain.Tenancy;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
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

namespace Flit.Admin.Tests.Tramites;

/// <summary>
/// HU #14997 (Épica #14676, Feature #14995) — los endpoints del lote de carga masiva exigen autenticación (401) y el permiso
/// <c>tramites.create</c> (403), igual que el resto de Trámites y que <c>/faltantes</c> (F1). Pipeline REAL; solo el repositorio
/// del lote, el interruptor OCR y la bandeja OT están sustituidos.
/// <para>Uso de ejemplo: token sin <c>tramites.create</c> en POST /lotes ⇒ 403 y el repositorio no se toca.</para>
/// </summary>
public sealed class CargaDocumentosLotesEndpointTests : IClassFixture<CargaDocumentosLotesEndpointTests.Factory>
{
    private const string Base = "/api/v1/tramites/carga-documentos/lotes";
    private const string Permiso = "tramites.create";
    private static readonly Guid TenantA = Guid.Parse("c0000000-0000-4000-8000-000000014997");
    private static readonly Guid UsuarioId = Guid.Parse("14997000-0000-4000-8000-000000000001");

    private readonly Factory _factory;

    public CargaDocumentosLotesEndpointTests(Factory factory)
    {
        _factory = factory;
        _factory.Repo.ClearReceivedCalls();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, string> Rutas => new()
    {
        { "POST", Base },
        { "GET", Base + "/activo" },
        { "GET", Base + "/" + "00000000-0000-4000-8000-000000000001" },
        { "POST", Base + "/00000000-0000-4000-8000-000000000001/archivos" },
    };

    private static HttpRequestMessage Pedido(string metodo, string ruta, string? token)
    {
        var req = new HttpRequestMessage(new HttpMethod(metodo), ruta);
        if (metodo == "POST" && !ruta.EndsWith("/archivos", StringComparison.Ordinal))
            req.Content = new StringContent("""{"instanceIds":[]}""", Encoding.UTF8, "application/json");
        if (token is not null)
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return req;
    }

    [Theory]
    [MemberData(nameof(Rutas))]
    public async Task SinToken_401_YNoSeTocaElRepositorio(string metodo, string ruta)
    {
        var r = await _factory.CreateClient().SendAsync(Pedido(metodo, ruta, null), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _factory.Repo.ReceivedCalls().Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(Rutas))]
    public async Task SinElPermiso_403_YNoSeTocaElRepositorio(string metodo, string ruta)
    {
        var r = await _factory.CreateClient().SendAsync(Pedido(metodo, ruta, Token(["tramites.read"])), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Forbidden, await r.Content.ReadAsStringAsync(Ct));
        _factory.Repo.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task ConElPermiso_ElLoteActivoSinLote_204()
    {
        var r = await _factory.CreateClient().SendAsync(Pedido("GET", Base + "/activo", Token([Permiso])), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.NoContent, await r.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task ConElPermiso_UnLoteAjenoOInexistente_404()
    {
        var r = await _factory.CreateClient().SendAsync(Pedido("GET", Base + "/00000000-0000-4000-8000-000000000001", Token([Permiso])), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.NotFound, await r.Content.ReadAsStringAsync(Ct));
    }

    public static TheoryData<string, string> RutasConLoteAjeno
    {
        get
        {
            const string id = "00000000-0000-4000-8000-0000000015a1";
            return new()
            {
                { "GET", Base + "/" + id },
                { "POST", Base + "/" + id + "/archivos" },
                { "POST", Base + "/" + id + "/iniciar" },
                { "GET", Base + "/" + id + "/revision" },
                { "PATCH", Base + "/" + id + "/revision" },
                { "GET", Base + "/" + id + "/archivos/" + id + "/contenido" },
                { "POST", Base + "/" + id + "/confirmar" },
                { "POST", Base + "/" + id + "/reintentar" },
                { "GET", Base + "/" + id + "/resultado" },
                { "POST", Base + "/" + id + "/cancelar" },
            };
        }
    }

    [Theory]
    [MemberData(nameof(RutasConLoteAjeno))]
    public async Task UnLoteDeLicenciasDelOt_EnCualquierRutaDeLaCompania_404_Indistinguible(string metodo, string ruta)
    {
        var id = Guid.Parse("00000000-0000-4000-8000-0000000015a1");
        _factory.Repo.ObtenerDelPrincipalAsync(id, TenantA, UsuarioId, Arg.Any<CancellationToken>()).Returns(new CargaDocumentosBatch
        {
            Id = id, TenantId = TenantA, PrincipalKey = UsuarioId, Kind = CargaDocumentosTipoLote.LicenciasOt,
            Status = CargaDocumentosLoteEstado.ListoRevision, DekWrapped = [1],
        });
        var req = Pedido(metodo, ruta, Token([Permiso]));
        if (metodo == "PATCH")
            req.Content = new StringContent("{}", Encoding.UTF8, "application/json");

        var r = await _factory.CreateClient().SendAsync(req, Ct);

        r.StatusCode.Should().Be(HttpStatusCode.NotFound, await r.Content.ReadAsStringAsync(Ct));
        await _factory.Repo.DidNotReceiveWithAnyArgs().AgregarArchivosAsync(default, default, default, default!, default, default, default, default);
    }

    private static string Token(IEnumerable<string> permisos)
    {
        var claims = new List<Claim>
        {
            new("sub", UsuarioId.ToString()),
            new("role", "Radicador"),
            new("role_code", "Radicador"),
            new("entity_type", "COMPANY"),
            new("tenant_id", TenantA.ToString()),
        };
        claims.AddRange(permisos.Select(p => new Claim("permissions", p)));
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://api.flit.co",
            Audience = "flit-api",
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('k', 64))), SecurityAlgorithms.HmacSha256),
        });
    }

    public sealed class Factory : WebApplicationFactory<Program>
    {
        public ICargaDocumentosLoteRepository Repo { get; } = Substitute.For<ICargaDocumentosLoteRepository>();

        public Factory()
        {
            Repo.ObtenerActivoAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<CargaDocumentosBatch?>(null));
            Repo.ObtenerDelPrincipalAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<CargaDocumentosBatch?>(null));
            Repo.ObtenerSettingsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(CargaDocumentosSettings.Default));
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.UseSetting("Security:ModulePermissionEnforcement:Enabled", "true");
            builder.ConfigureTestServices(services =>
            {
                // Sin los procesos en segundo plano de la carga (purga a los 30 s, worker de análisis): consultarían el doble de
                // Repo y romperían las aserciones «sin llamadas» cuando la prueba tarda más que su retraso inicial.
                var procesos = services.Where(d => d.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService)
                    && d.ImplementationType?.Name is "CargaDocumentosPurgaProcessor" or "CargaDocumentosProcessor").ToList();
                foreach (var d in procesos)
                    services.Remove(d);
                services.AddScoped(_ => Repo);
                services.AddScoped(_ =>
                {
                    var ocr = Substitute.For<ICargaDocumentosOcrSwitch>();
                    ocr.GetAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new CargaDocumentosOcrConfig(true, 200)));
                    return ocr;
                });
                services.AddScoped(_ =>
                {
                    var bandeja = Substitute.For<IOtClientProcedureRepository>();
                    bandeja.ResolveTransitOfficeIdAsync(Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
                        .Returns(Task.FromResult<Guid?>(null));
                    return bandeja;
                });
                services.AddScoped<ITenantScopeResolver>(_ => new SingleScope());
                services.RemoveAll<ISessionCutoffReader>();
                services.RemoveAll<ISessionActivityReader>();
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

    private sealed class SingleScope : ITenantScopeResolver
    {
        public Task<TenantScope> ResolveAsync(Guid tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(TenantScope.Single(tenantId));
    }
}
