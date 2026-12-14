using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Infrastructure.Persistence;
using Flit.Queries.Domain.Tenancy;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.CargaDocumentos.LicenciasOt;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.AdminOt;

/// <summary>
/// HU #15066 (Épica #14676) — <c>/api/v1/admin/ot/licencias/lotes</c>: autenticación (401), solo OT (403 a una compañía), organismo
/// resoluble (403 <c>sin_organismo</c>), Quipux (403 <c>QUIPUX_READONLY</c>), Super Admin con <c>transitOfficeId</c> y lote ajeno o de
/// otro tipo (404). Pipeline REAL; solo el repositorio del lote, la bandeja, el catálogo y el puerto Quipux/LT están sustituidos.
/// </summary>
public sealed class LicenciasOtLoteEndpointTests : IClassFixture<LicenciasOtLoteEndpointTests.Factory>
{
    private const string Ruta = "/api/v1/admin/ot/licencias/lotes";
    private static readonly Guid TenantOt = Guid.Parse("0e000000-0000-4000-8000-000000015066");
    private static readonly Guid TenantSuperAdmin = Guid.Parse("5a000000-0000-4000-8000-000000015066");
    private static readonly Guid TenantCompania = Guid.Parse("c0000000-0000-4000-8000-000000015066");
    private static readonly Guid Organismo = Guid.Parse("07000000-0000-4000-8000-000000015066");
    private static readonly Guid UsuarioId = Guid.Parse("15066000-0000-4000-8000-000000000001");
    private static readonly Guid LoteAjeno = Guid.Parse("00000000-0000-4000-8000-000000000001");

    private readonly Factory _factory;

    public LicenciasOtLoteEndpointTests(Factory factory)
    {
        _factory = factory;
        _factory.Reiniciar();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, string> Rutas => new()
    {
        { "POST", Ruta },
        { "GET", Ruta + "/activo" },
        { "GET", Ruta + "/" + LoteAjeno },
        { "POST", Ruta + "/" + LoteAjeno + "/archivos" },
        { "POST", Ruta + "/" + LoteAjeno + "/iniciar" },
        { "GET", Ruta + "/" + LoteAjeno + "/revision" },
        { "PATCH", Ruta + "/" + LoteAjeno + "/revision" },
        { "POST", Ruta + "/" + LoteAjeno + "/confirmar" },
        { "GET", Ruta + "/" + LoteAjeno + "/resultado" },
        { "POST", Ruta + "/" + LoteAjeno + "/cancelar" },
    };

    private static HttpRequestMessage Pedido(string metodo, string ruta, string? token)
    {
        var req = new HttpRequestMessage(new HttpMethod(metodo), ruta);
        if (metodo is "POST" or "PATCH" && !ruta.EndsWith("/archivos", StringComparison.Ordinal))
            req.Content = new StringContent("{}", Encoding.UTF8, "application/json");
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
        _factory.Lotes.ReceivedCalls().Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(Rutas))]
    public async Task UsuarioDeCompania_403_PorOtModulePolicy(string metodo, string ruta)
    {
        var r = await _factory.CreateClient().SendAsync(Pedido(metodo, ruta, Token(TenantCompania, "Radicador", "COMPANY")), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        _factory.Lotes.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task TenantOtSinOrganismo_403_SinOrganismo()
    {
        _factory.Bandeja.ResolveTransitOfficeIdAsync(TenantOt, Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).Returns((Guid?)null);

        var r = await _factory.CreateClient().SendAsync(Pedido("POST", Ruta, OtAdmin()), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Raiz(r)).GetProperty("error").GetString().Should().Be("sin_organismo");
        await _factory.Lotes.DidNotReceiveWithAnyArgs().CrearAsync(default!, default);
    }

    [Fact]
    public async Task OtConQuipux_403_QuipuxReadonly_SinCrearElLote()
    {
        _factory.Puerto.QuipuxSoloLecturaAsync(TenantOt, Arg.Any<CancellationToken>()).Returns(true);
        var cuerpo = new StringContent($$"""{"instanceIds":["{{Guid.NewGuid()}}"]}""", Encoding.UTF8, "application/json");
        var req = Pedido("POST", Ruta, OtAdmin());
        req.Content = cuerpo;

        var r = await _factory.CreateClient().SendAsync(req, Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Raiz(r)).GetProperty("error").GetString().Should().Be("QUIPUX_READONLY");
        await _factory.Lotes.DidNotReceiveWithAnyArgs().CrearAsync(default!, default);
    }

    [Fact]
    public async Task OtSinTramites_400_SeleccionVacia()
    {
        var r = await _factory.CreateClient().SendAsync(Pedido("POST", Ruta, OtAdmin()), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.BadRequest, await r.Content.ReadAsStringAsync(Ct));
        (await Raiz(r)).GetProperty("error").GetString().Should().Be("seleccion_vacia");
    }

    [Fact]
    public async Task SuperAdminSinTransitOfficeId_400()
    {
        var r = await _factory.CreateClient().SendAsync(Pedido("POST", Ruta, Token(TenantSuperAdmin, "SuperAdmin", null)), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Raiz(r)).GetProperty("error").GetString().Should().Be("transit_office_requerido");
    }

    [Fact]
    public async Task OtLoteActivoSinLote_204()
    {
        var r = await _factory.CreateClient().SendAsync(Pedido("GET", Ruta + "/activo", OtAdmin()), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.NoContent, await r.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task OtLoteAjenoOInexistente_404()
    {
        var r = await _factory.CreateClient().SendAsync(Pedido("GET", Ruta + "/" + LoteAjeno + "/revision", OtAdmin()), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.NotFound, await r.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task OtLoteDeDocumentos_NoSeVePorLaRutaDeLicencias_404()
    {
        _factory.Lotes.ObtenerDelPrincipalAsync(LoteAjeno, TenantOt, UsuarioId, Arg.Any<CancellationToken>()).Returns(new CargaDocumentosBatch
        {
            Id = LoteAjeno, TenantId = TenantOt, PrincipalKey = UsuarioId, Kind = CargaDocumentosTipoLote.Documentos,
            Status = CargaDocumentosLoteEstado.ListoRevision,
        });

        var r = await _factory.CreateClient().SendAsync(Pedido("GET", Ruta + "/" + LoteAjeno + "/revision", OtAdmin()), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    public static TheoryData<string, string> RutasConLote => new()
    {
        { "GET", Ruta + "/" + LoteAjeno },
        { "POST", Ruta + "/" + LoteAjeno + "/archivos" },
        { "POST", Ruta + "/" + LoteAjeno + "/iniciar" },
        { "GET", Ruta + "/" + LoteAjeno + "/revision" },
        { "PATCH", Ruta + "/" + LoteAjeno + "/revision" },
        { "GET", Ruta + "/" + LoteAjeno + "/archivos/" + LoteAjeno + "/contenido" },
        { "POST", Ruta + "/" + LoteAjeno + "/confirmar" },
        { "POST", Ruta + "/" + LoteAjeno + "/reintentar" },
        { "GET", Ruta + "/" + LoteAjeno + "/resultado" },
        { "POST", Ruta + "/" + LoteAjeno + "/cancelar" },
    };

    [Theory]
    [MemberData(nameof(RutasConLote))]
    public async Task OtLoteDeDocumentos_EnCualquierRutaDeLicencias_404_Indistinguible(string metodo, string ruta)
    {
        _factory.Lotes.ObtenerDelPrincipalAsync(LoteAjeno, TenantOt, UsuarioId, Arg.Any<CancellationToken>()).Returns(new CargaDocumentosBatch
        {
            Id = LoteAjeno, TenantId = TenantOt, PrincipalKey = UsuarioId, Kind = CargaDocumentosTipoLote.Documentos,
            Status = CargaDocumentosLoteEstado.ListoRevision,
        });
        var req = Pedido(metodo, ruta, OtAdmin());
        if (metodo == "POST" && ruta.EndsWith("/archivos", StringComparison.Ordinal))
        {
            var multi = new MultipartFormDataContent { { new ByteArrayContent("%PDF-1.4"u8.ToArray()), "file", "a.pdf" } };
            req.Content = multi;
        }

        var r = await _factory.CreateClient().SendAsync(req, Ct);

        r.StatusCode.Should().Be(HttpStatusCode.NotFound, await r.Content.ReadAsStringAsync(Ct));
        (await Raiz(r)).GetProperty("error").GetString().Should().Be("lote_no_encontrado");
        await _factory.Lotes.DidNotReceiveWithAnyArgs().AgregarArchivosAsync(default, default, default, default!, default, default, default, default);
    }

    [Fact]
    public async Task OtSubirMasDe20Mb_413_SinLeerElCuerpo()
    {
        _factory.Lotes.ObtenerDelPrincipalAsync(LoteAjeno, TenantOt, UsuarioId, Arg.Any<CancellationToken>()).Returns(new CargaDocumentosBatch
        {
            Id = LoteAjeno, TenantId = TenantOt, PrincipalKey = UsuarioId, Kind = CargaDocumentosTipoLote.LicenciasOt,
            Status = CargaDocumentosLoteEstado.Subiendo, DekWrapped = [1],
        });
        var grande = new byte[22 * 1024 * 1024];
        "%PDF-1.4"u8.CopyTo(grande);
        var req = Pedido("POST", Ruta + "/" + LoteAjeno + "/archivos", OtAdmin());
        req.Content = new MultipartFormDataContent { { new ByteArrayContent(grande), "file", "grande.pdf" } };

        var r = await _factory.CreateClient().SendAsync(req, Ct);

        r.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge, await r.Content.ReadAsStringAsync(Ct));
        await _factory.Lotes.DidNotReceiveWithAnyArgs().AgregarArchivosAsync(default, default, default, default!, default, default, default, default);
    }

    private static async Task<JsonElement> Raiz(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement.Clone();

    private static string OtAdmin() => Token(TenantOt, "ot_admin", "TRANSIT_OFFICE");

    private static string Token(Guid tenantId, string role, string? entityType)
    {
        var claims = new List<Claim>
        {
            new("sub", UsuarioId.ToString()),
            new("role", role),
            new("role_code", role),
            new("tenant_id", tenantId.ToString()),
        };
        if (entityType is not null)
            claims.Add(new Claim("entity_type", entityType));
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
        private readonly string _baseEnMemoria = $"flit-15066-{Guid.NewGuid()}";

        public ICargaDocumentosLoteRepository Lotes { get; } = Substitute.For<ICargaDocumentosLoteRepository>();
        public IOtClientProcedureRepository Bandeja { get; } = Substitute.For<IOtClientProcedureRepository>();
        public ITransitOfficeCatalog Catalogo { get; } = Substitute.For<ITransitOfficeCatalog>();
        public ICargaLicenciasOtPuerto Puerto { get; } = Substitute.For<ICargaLicenciasOtPuerto>();

        public Factory() => Reiniciar();

        public void Reiniciar()
        {
            NSubstitute.ClearExtensions.ClearExtensions.ClearSubstitute(Lotes);
            NSubstitute.ClearExtensions.ClearExtensions.ClearSubstitute(Bandeja);
            NSubstitute.ClearExtensions.ClearExtensions.ClearSubstitute(Catalogo);
            NSubstitute.ClearExtensions.ClearExtensions.ClearSubstitute(Puerto);

            Catalogo.Exists(Arg.Any<Guid>()).Returns(true);
            Bandeja.ResolveTransitOfficeIdAsync(TenantOt, Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).Returns(Organismo);
            Puerto.QuipuxSoloLecturaAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(false);
            Lotes.ObtenerSettingsAsync(Arg.Any<CancellationToken>()).Returns(CargaDocumentosSettings.Default);
            Lotes.ObtenerActivoAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<CargaDocumentosBatch?>(null));
            Lotes.ObtenerDelPrincipalAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<CargaDocumentosBatch?>(null));
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.ConfigureTestServices(services =>
            {
                var procesos = services.Where(d => d.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService)
                    && d.ImplementationType?.Name is "CargaDocumentosPurgaProcessor" or "CargaDocumentosProcessor").ToList();
                foreach (var d in procesos)
                    services.Remove(d);
                services.AddScoped(_ => Lotes);
                services.RemoveAll<IOtClientProcedureRepository>();
                services.AddScoped(_ => Bandeja);
                services.RemoveAll<ITransitOfficeCatalog>();
                services.AddScoped(_ => Catalogo);
                services.RemoveAll<ICargaLicenciasOtPuerto>();
                services.AddScoped(_ => Puerto);
                services.AddScoped(_ =>
                {
                    var ocr = Substitute.For<ICargaDocumentosOcrSwitch>();
                    ocr.GetAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new CargaDocumentosOcrConfig(true, 200)));
                    return ocr;
                });
                services.AddScoped<ITenantScopeResolver>(_ => new SingleScope());
                var opciones = new DbContextOptionsBuilder<FlitDbContext>().UseInMemoryDatabase(_baseEnMemoria).Options;
                services.RemoveAll<FlitDbContext>();
                services.AddScoped(_ => new FlitDbContext(opciones));
            });
        }
    }

    private sealed class SingleScope : ITenantScopeResolver
    {
        public Task<TenantScope> ResolveAsync(Guid tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(TenantScope.Single(tenantId));
    }
}
