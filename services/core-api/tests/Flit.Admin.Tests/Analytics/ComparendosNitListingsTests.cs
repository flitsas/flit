using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Flit.Admin.Application.Companies.Settings.GetComparendosMetrics;
using Flit.Admin.Domain.Companies.Settings;
using Flit.Admin.Tests.Companies;
using Flit.Api.Comparendos;
using Flit.Comparendos.Grpc.V1;
using FluentAssertions;
using Grpc.Core;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Analytics;

/// <summary>
/// HU #14758 (Feature #14755, ADR-0094) — GET /api/v1/analytics/comparendos-metrics/{nitId}/comparendos y /resoluciones: el detalle de
/// cada tarjeta, con las mismas reglas de acceso que las tarjetas. Core-comparendos se reemplaza por un doble.
/// </summary>
public sealed class ComparendosNitListingsTests : IClassFixture<ComparendosNitListingsTests.Host>
{
    private static readonly Guid Empresa = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid OtraEmpresa = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid SinProducto = Guid.Parse("66666666-6666-6666-6666-666666666666");
    private static readonly Guid NitUno = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly Guid NitAjeno = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000009");
    private static readonly ComparendosNitHeader Cabecera = new(NitUno, "NIT", "900123456-8", "ALFA RENTING S.A.S.");

    private readonly Host _host;

    public ComparendosNitListingsTests(Host host)
    {
        _host = host;
        _host.Cliente.Reset();
    }

    private static string Comparendos(Guid nit) => $"/api/v1/analytics/comparendos-metrics/{nit}/comparendos";

    private static string Resoluciones(Guid nit) => $"/api/v1/analytics/comparendos-metrics/{nit}/resoluciones";

    public sealed class Host : IDisposable
    {
        private readonly WebApplicationFactory<Program> _root = new();

        public DobleListados Cliente { get; } = new();

        public WebApplicationFactory<Program> Fabrica { get; }

        public Host()
        {
            Fabrica = _root.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            {
                s.AddScoped<ITenantProductFlags>(_ => new Productos());
                s.AddScoped<IComparendosNitListingsClient>(_ => Cliente);
            }));
        }

        public void Dispose()
        {
            Fabrica.Dispose();
            _root.Dispose();
        }
    }

    private sealed class Productos : ITenantProductFlags
    {
        public Task<TenantProductFlags> GetAsync(Guid tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TenantProductFlags(Tramites: true, Comparendos: tenantId != SinProducto));
    }

    public sealed class DobleListados : IComparendosNitListingsClient
    {
        public List<(Guid Tenant, Guid Nit, int Page, int PageSize)> Llamadas { get; } = [];

        public bool Caido { get; set; }

        public ComparendosNitFilter? UltimoFiltro { get; private set; }

        public static ComparendosNitFilterOptions Opciones { get; } = new(["Cobro coactivo", "Pagado"], ["SDM BOGOTA", "SDM MEDELLIN"]);

        public void Reset()
        {
            Llamadas.Clear();
            Caido = false;
            UltimoFiltro = null;
        }

        private void Registrar(Guid tenant, Guid nit, int page, int pageSize, ComparendosNitFilter? filter)
        {
            UltimoFiltro = filter;
            Llamadas.Add((tenant, nit, page, pageSize));
            if (Caido)
                throw new ComparendosUnavailableException("simulado");
            if (nit == NitAjeno)
                throw new ComparendosNitNotFoundException("simulado");
        }

        public Task<ComparendosNitPage<NitComparendoItem>> ListComparendosAsync(Guid tenantId, Guid nitId, int page, int pageSize, ComparendosNitFilter? filter, CancellationToken cancellationToken = default)
        {
            Registrar(tenantId, nitId, page, pageSize, filter);
            return Task.FromResult(new ComparendosNitPage<NitComparendoItem>(
                Cabecera,
                [new NitComparendoItem(Guid.Parse("bbbbbbbb-0000-4000-8000-000000000001"), "11001000000000000001", "2026-01-10", "ABC123", "C02", "Estacionar en sitio prohibido", "SDM BOGOTA", "Cobro coactivo", 922115m)],
                5, page, pageSize, Opciones, 4500000.50m));
        }

        public Task<ComparendosNitPage<NitResolutionItem>> ListResolutionsAsync(Guid tenantId, Guid nitId, int page, int pageSize, ComparendosNitFilter? filter, CancellationToken cancellationToken = default)
        {
            Registrar(tenantId, nitId, page, pageSize, filter);
            return Task.FromResult(new ComparendosNitPage<NitResolutionItem>(
                Cabecera,
                [new NitResolutionItem(Guid.Parse("cccccccc-0000-4000-8000-000000000001"), "9485", "2016-08-07", "1", null, "SDM BOGOTA", "Cobro coactivo", null)],
                1, page, pageSize, Opciones, 0m));
        }
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> GetAsync(string url, string token)
    {
        var client = _host.Fabrica.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        var texto = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return (response.StatusCode, string.IsNullOrWhiteSpace(texto) ? default : JsonElement.Parse(texto));
    }

    /// <summary>Usuario de un organismo de tránsito por la señal <c>entity_type</c> (sin depender de las sobrecargas de TestTokenFactory).</summary>
    private static string TokenDeOrganismo(string rol)
    {
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://api.flit.co",
            Audience = "flit-api",
            Subject = new ClaimsIdentity(
            [
                new Claim("sub", "11111111-1111-1111-1111-111111111111"),
                new Claim("role", rol),
                new Claim("role_code", rol),
                new Claim("tenant_id", Empresa.ToString()),
                new Claim("entity_type", "TRANSIT_OFFICE"),
                new Claim("permissions", "dashboard.read"),
            ]),
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('k', 64))), SecurityAlgorithms.HmacSha256),
        });
    }

    [Fact]
    public async Task HU14758_AC1_Comparendos_DelNitDeLaEmpresa_ConElContratoDelFront()
    {
        var (status, body) = await GetAsync($"{Comparendos(NitUno)}?page=2&pageSize=20", TestTokenFactory.CreateAdminCompanyToken(Empresa));

        status.Should().Be(HttpStatusCode.OK);
        body.GetProperty("moduleEnabled").GetBoolean().Should().BeTrue();
        var nit = body.GetProperty("nit");
        (nit.GetProperty("nitId").GetGuid(), nit.GetProperty("documentType").GetString(), nit.GetProperty("nit").GetString(), nit.GetProperty("businessName").GetString())
            .Should().Be((NitUno, "NIT", "900123456-8", "ALFA RENTING S.A.S."));
        (body.GetProperty("total").GetInt32(), body.GetProperty("page").GetInt32(), body.GetProperty("pageSize").GetInt32()).Should().Be((5, 2, 20));
        var item = body.GetProperty("items").EnumerateArray().Single();
        item.GetProperty("id").GetGuid().Should().Be(Guid.Parse("bbbbbbbb-0000-4000-8000-000000000001"));
        item.GetProperty("number").GetString().Should().Be("11001000000000000001");
        item.GetProperty("imposedOn").GetString().Should().Be("2026-01-10");
        item.GetProperty("plate").GetString().Should().Be("ABC123");
        item.GetProperty("infractionCode").GetString().Should().Be("C02");
        item.GetProperty("infractionDescription").GetString().Should().Be("Estacionar en sitio prohibido");
        item.GetProperty("transitOffice").GetString().Should().Be("SDM BOGOTA");
        item.GetProperty("legalStatus").GetString().Should().Be("Cobro coactivo");
        item.GetProperty("value").GetDecimal().Should().Be(922115m);
        body.GetProperty("totalValue").GetDecimal().Should().Be(4500000.50m, "suma de todo lo filtrado, no de la página");
        _host.Cliente.Llamadas.Should().Equal([(Empresa, NitUno, 2, 20)]);
    }

    [Fact]
    public async Task HU14758_AC2_Resoluciones_DelNit_ConElContratoDelFront()
    {
        var (status, body) = await GetAsync(Resoluciones(NitUno), TestTokenFactory.CreateAdminCompanyToken(Empresa));

        status.Should().Be(HttpStatusCode.OK);
        body.GetProperty("moduleEnabled").GetBoolean().Should().BeTrue();
        body.GetProperty("nit").GetProperty("nit").GetString().Should().Be("900123456-8");
        (body.GetProperty("total").GetInt32(), body.GetProperty("page").GetInt32(), body.GetProperty("pageSize").GetInt32()).Should().Be((1, 1, 10));
        var item = body.GetProperty("items").EnumerateArray().Single();
        item.GetProperty("number").GetString().Should().Be("9485");
        item.GetProperty("date").GetString().Should().Be("2016-08-07");
        item.GetProperty("type").GetString().Should().Be("1");
        item.GetProperty("sourceComparendoNumber").ValueKind.Should().Be(JsonValueKind.Null);
        item.GetProperty("secretaria").GetString().Should().Be("SDM BOGOTA");
        item.GetProperty("sourceStatus").GetString().Should().Be("Cobro coactivo");
        item.GetProperty("value").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Theory]
    [InlineData(7, 10)]
    [InlineData(0, 10)]
    [InlineData(100, 10)]
    [InlineData(10, 10)]
    [InlineData(20, 20)]
    [InlineData(30, 30)]
    [InlineData(50, 50)]
    public async Task HU14758_AC3_PageSize_SoloAdmite10_20_30_50_ElRestoEs10(int pedido, int esperado)
    {
        var (status, body) = await GetAsync($"{Comparendos(NitUno)}?pageSize={pedido}&page=-3", TestTokenFactory.CreateAdminCompanyToken(Empresa));

        status.Should().Be(HttpStatusCode.OK);
        (body.GetProperty("page").GetInt32(), body.GetProperty("pageSize").GetInt32()).Should().Be((1, esperado));
        _host.Cliente.Llamadas.Should().Equal([(Empresa, NitUno, 1, esperado)]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HU14758_AC4_SinProducto_ModuloInactivo_SinDatos_YSinLlamarAComparendos(bool resoluciones)
    {
        var url = resoluciones ? Resoluciones(NitUno) : Comparendos(NitUno);

        var (status, body) = await GetAsync(url, TestTokenFactory.CreateAdminCompanyToken(SinProducto));

        status.Should().Be(HttpStatusCode.OK);
        body.GetProperty("moduleEnabled").GetBoolean().Should().BeFalse();
        body.GetProperty("items").GetArrayLength().Should().Be(0);
        body.GetProperty("total").GetInt32().Should().Be(0);
        body.GetProperty("totalValue").GetDecimal().Should().Be(0m);
        _host.Cliente.Llamadas.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HU14758_AC5_SuperAdmin_RequiereTenantId_ConEl_Recibe200_SinEl_400(bool resoluciones)
    {
        var url = resoluciones ? Resoluciones(NitUno) : Comparendos(NitUno);
        var token = TestTokenFactory.CreateOtAdminToken(Empresa, "SuperAdmin");

        var sin = await GetAsync(url, token);
        sin.Status.Should().Be(HttpStatusCode.BadRequest);
        _host.Cliente.Llamadas.Should().BeEmpty();

        var con = await GetAsync($"{url}?tenantId={OtraEmpresa}", token);
        con.Status.Should().Be(HttpStatusCode.OK);
        _host.Cliente.Llamadas.Should().ContainSingle().Which.Tenant.Should().Be(OtraEmpresa);
    }

    [Fact]
    public async Task HU14758_AC5_UsuarioDeCompania_PidiendoOtraEmpresa_Recibe403()
    {
        var (status, _) = await GetAsync($"{Comparendos(NitUno)}?tenantId={OtraEmpresa}", TestTokenFactory.CreateAdminCompanyToken(Empresa));

        status.Should().Be(HttpStatusCode.Forbidden);
        _host.Cliente.Llamadas.Should().BeEmpty();
    }

    [Theory]
    [InlineData("ot_admin", false)]
    [InlineData("operador_ot", true)]
    [InlineData("gestor_ot", true)]
    public async Task HU14758_AC5_UsuarioDeOrganismoDeTransito_Recibe403_SinLlamarAComparendos(string rol, bool porEntidad)
    {
        var token = porEntidad ? TokenDeOrganismo(rol) : TestTokenFactory.CreateOtAdminToken(Empresa, rol);

        (await GetAsync(Comparendos(NitUno), token)).Status.Should().Be(HttpStatusCode.Forbidden);
        (await GetAsync(Resoluciones(NitUno), token)).Status.Should().Be(HttpStatusCode.Forbidden);
        _host.Cliente.Llamadas.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HU14758_AC6_NitInexistenteEliminadoOAjeno_Recibe404_ConCodigoEstable(bool resoluciones)
    {
        var url = resoluciones ? Resoluciones(NitAjeno) : Comparendos(NitAjeno);

        var (status, body) = await GetAsync(url, TestTokenFactory.CreateAdminCompanyToken(Empresa));

        status.Should().Be(HttpStatusCode.NotFound);
        body.GetProperty("code").GetString().Should().Be("nit_not_found");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HU14758_AC7_ComparendosNoDisponible_Error503Controlado_ConCodigoEstable(bool resoluciones)
    {
        _host.Cliente.Caido = true;
        var url = resoluciones ? Resoluciones(NitUno) : Comparendos(NitUno);

        var (status, body) = await GetAsync(url, TestTokenFactory.CreateAdminCompanyToken(Empresa));

        status.Should().Be(HttpStatusCode.ServiceUnavailable);
        body.GetProperty("code").GetString().Should().Be("comparendos_unavailable");
    }

    [Fact]
    public async Task HU14758_AC7_SinToken_Recibe401_YUnNitQueNoEsGuid_Recibe404DelRouter()
    {
        var anonimo = await _host.Fabrica.CreateClient().GetAsync(Comparendos(NitUno), TestContext.Current.CancellationToken);
        anonimo.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var (status, _) = await GetAsync("/api/v1/analytics/comparendos-metrics/no-es-guid/comparendos", TestTokenFactory.CreateAdminCompanyToken(Empresa));
        status.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task HU14758_Filtros_Comparendos_PasanTodosLosFiltrosYSuman_FilterOptions()
    {
        var (status, body) = await GetAsync($"{Comparendos(NitUno)}?q=abc&from=2026-01-01&to=2026-02-28&status=Cobro%20coactivo&office=SDM%20BOGOTA", TestTokenFactory.CreateAdminCompanyToken(Empresa));

        status.Should().Be(HttpStatusCode.OK);
        _host.Cliente.UltimoFiltro.Should().BeEquivalentTo(new ComparendosNitFilter("abc", new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 28), ["Cobro coactivo"], ["SDM BOGOTA"]));
        var opciones = body.GetProperty("filterOptions");
        opciones.GetProperty("statuses").EnumerateArray().Select(x => x.GetString()).Should().Equal("Cobro coactivo", "Pagado");
        opciones.GetProperty("offices").EnumerateArray().Select(x => x.GetString()).Should().Equal("SDM BOGOTA", "SDM MEDELLIN");
    }

    [Fact]
    public async Task HU14758_Filtros_Resoluciones_PasanTodosLosFiltrosYSuman_FilterOptions()
    {
        var (status, body) = await GetAsync($"{Resoluciones(NitUno)}?q=9485&from=2016-01-01&status=Firme&office=SDM%20BOGOTA", TestTokenFactory.CreateAdminCompanyToken(Empresa));

        status.Should().Be(HttpStatusCode.OK);
        _host.Cliente.UltimoFiltro.Should().BeEquivalentTo(new ComparendosNitFilter("9485", new DateOnly(2016, 1, 1), null, ["Firme"], ["SDM BOGOTA"]));
        body.GetProperty("filterOptions").GetProperty("offices").GetArrayLength().Should().Be(2);
    }

    [Fact]
    public async Task HU14758_Filtros_ParametrosRepetidos_LlegaCadaOcurrenciaTalCual_SinPartirPorComa()
    {
        var token = TestTokenFactory.CreateAdminCompanyToken(Empresa);
        var (status, _) = await GetAsync($"{Comparendos(NitUno)}?status=Pendiente&status=%20Cobro%20coactivo&status=&status=Pendiente&office=SECRETARIA%20DE%20MOVILIDAD%20DE%20BOGOTA%2C%20D.C.&office=SDM%20MEDELLIN", token);
        status.Should().Be(HttpStatusCode.OK);
        _host.Cliente.UltimoFiltro!.Statuses.Should().Equal("Pendiente", "Cobro coactivo");
        _host.Cliente.UltimoFiltro.Offices.Should().Equal("SECRETARIA DE MOVILIDAD DE BOGOTA, D.C.", "SDM MEDELLIN");

        (status, _) = await GetAsync($"{Resoluciones(NitUno)}?status=Firme,Otro&office=&office=%20", token);
        status.Should().Be(HttpStatusCode.OK);
        _host.Cliente.UltimoFiltro!.Statuses.Should().Equal("Firme,Otro");
        _host.Cliente.UltimoFiltro.Offices.Should().BeNull("solo valores vacíos es «sin filtro»");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HU14758_Filtros_SinFiltros_RespuestaIgualQueAntesMasFilterOptions(bool resoluciones)
    {
        var (status, body) = await GetAsync(resoluciones ? Resoluciones(NitUno) : Comparendos(NitUno), TestTokenFactory.CreateAdminCompanyToken(Empresa));

        status.Should().Be(HttpStatusCode.OK);
        _host.Cliente.UltimoFiltro.Should().Be(ComparendosNitFilter.None);
        body.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("moduleEnabled", "nit", "items", "total", "totalValue", "page", "pageSize", "filterOptions");
    }

    [Theory]
    [InlineData("from=2026-13-01")]
    [InlineData("to=01/02/2026")]
    [InlineData("from=2026-03-01&to=2026-02-01")]
    public async Task HU14758_Filtros_FechaInvalidaODesdeMayorQueHasta_Responde400InvalidFilter(string consulta)
    {
        foreach (var url in new[] { Comparendos(NitUno), Resoluciones(NitUno) })
        {
            var (status, body) = await GetAsync($"{url}?{consulta}", TestTokenFactory.CreateAdminCompanyToken(Empresa));

            status.Should().Be(HttpStatusCode.BadRequest);
            body.GetProperty("code").GetString().Should().Be("invalid_filter");
        }

        _host.Cliente.Llamadas.Should().BeEmpty();
    }

    [Fact]
    public async Task HU14758_Filtros_ModuloInactivo_DevuelveFilterOptionsVacios()
    {
        var (status, body) = await GetAsync($"{Comparendos(NitUno)}?q=x&tenantId={SinProducto}", TestTokenFactory.CreateAdminCompanyToken(SinProducto));

        status.Should().Be(HttpStatusCode.OK);
        body.GetProperty("filterOptions").GetProperty("statuses").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task HU14758_Filtros_ClienteGrpc_EnviaFiltrosYMapeaOpciones_YInvalidArgumentEsFiltroInvalido()
    {
        var grpc = Substitute.For<ComparendosService.ComparendosServiceClient>();
        ListarComparendosPorNitRequest? pedido = null;
        grpc.ListarComparendosPorNitAsync(Arg.Any<ListarComparendosPorNitRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(llamada =>
            {
                pedido = llamada.Arg<ListarComparendosPorNitRequest>();
                var r = new ListarComparendosPorNitResponse { Nit = new MetricasNitCabecera { NitId = NitUno.ToString(), TipoDocumento = "NIT", Nit = "900123456-8" }, Total = 0, Pagina = 1, Tamano = 10 };
                r.OpcionesFiltro = new OpcionesFiltroNit();
                r.OpcionesFiltro.Estados.Add("Pagado");
                r.OpcionesFiltro.Oficinas.Add("SDM BOGOTA");
                return Llamada(r);
            });
        var cliente = new GrpcComparendosListadosClient(grpc, NullLogger<GrpcComparendosListadosClient>.Instance);

        var pagina = await cliente.ListComparendosAsync(Empresa, NitUno, 1, 10, new ComparendosNitFilter("abc", new DateOnly(2026, 1, 1), null, ["Pagado", "Otro"], ["SDM BOGOTA"]), TestContext.Current.CancellationToken);

        (pedido!.Q, pedido.Desde, pedido.Hasta).Should().Be(("abc", "2026-01-01", string.Empty));
        pedido.Estados.Should().Equal("Pagado", "Otro");
        pedido.Oficinas.Should().Equal("SDM BOGOTA");
        pagina.FilterOptions!.Statuses.Should().Equal("Pagado");
        pagina.FilterOptions.Offices.Should().Equal("SDM BOGOTA");

        grpc.ListarComparendosPorNitAsync(Arg.Any<ListarComparendosPorNitRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(_ => Falla<ListarComparendosPorNitResponse>(StatusCode.InvalidArgument));
        var act = () => cliente.ListComparendosAsync(Empresa, NitUno, 1, 10, null, TestContext.Current.CancellationToken);
        await act.Should().ThrowAsync<ComparendosInvalidFilterException>();
    }

    // ── Cliente gRPC y registro ──────────────────────────────────────────────────────────────────────────────────

    private static AsyncUnaryCall<T> Llamada<T>(T r) =>
        new(Task.FromResult(r), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => new Metadata(), () => { });

    private static AsyncUnaryCall<T> Falla<T>(StatusCode codigo) =>
        new(Task.FromException<T>(new RpcException(new Status(codigo, "x"))), Task.FromResult(new Metadata()), () => new Status(codigo, "x"), () => new Metadata(), () => { });

    [Fact]
    public async Task HU14758_AC1_ClienteGrpc_EnviaEmpresaNitPaginaYMapeaLosCampos()
    {
        var grpc = Substitute.For<ComparendosService.ComparendosServiceClient>();
        Metadata? enviada = null;
        ListarComparendosPorNitRequest? pedido = null;
        grpc.ListarComparendosPorNitAsync(Arg.Any<ListarComparendosPorNitRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(llamada =>
            {
                pedido = llamada.Arg<ListarComparendosPorNitRequest>();
                enviada = llamada.Arg<Metadata>();
                var r = new ListarComparendosPorNitResponse
                {
                    Nit = new MetricasNitCabecera { NitId = NitUno.ToString(), TipoDocumento = "NIT", Nit = "900123456-8", RazonSocial = "ALFA RENTING S.A.S." },
                    Total = 5,
                    Pagina = 2,
                    Tamano = 20,
                };
                r.Comparendos.Add(new ComparendoNit { Id = Guid.Empty.ToString(), Numero = "C-1", FechaImposicion = "2026-01-10", Placa = "ABC123", Valor = "922115.00" });
                r.Comparendos.Add(new ComparendoNit { Id = Guid.Empty.ToString(), Numero = "C-2", Valor = "0.00" });
                return Llamada(r);
            });

        var pagina = await new GrpcComparendosListadosClient(grpc, NullLogger<GrpcComparendosListadosClient>.Instance)
            .ListComparendosAsync(Empresa, NitUno, 2, 20, null, TestContext.Current.CancellationToken);

        enviada!.GetValue("x-flit-tenant-id").Should().Be(Empresa.ToString());
        (pedido!.NitId, pedido.Pagina, pedido.Tamano).Should().Be((NitUno.ToString(), 2, 20));
        (pagina.Total, pagina.Page, pagina.PageSize, pagina.Nit).Should().Be((5, 2, 20, Cabecera));
        pagina.Items[0].Should().Be(new NitComparendoItem(Guid.Empty, "C-1", "2026-01-10", "ABC123", null, null, null, null, 922115m));
        pagina.Items[1].ImposedOn.Should().BeNull("el texto vacío del proto es «sin dato»");
    }

    [Fact]
    public async Task HU14758_AC2_ClienteGrpc_MapeaResolucionesConValorOpcional()
    {
        var grpc = Substitute.For<ComparendosService.ComparendosServiceClient>();
        grpc.ListarResolucionesPorNitAsync(Arg.Any<ListarResolucionesPorNitRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                var r = new ListarResolucionesPorNitResponse
                {
                    Nit = new MetricasNitCabecera { NitId = NitUno.ToString(), TipoDocumento = "NIT", Nit = "900123456-8", RazonSocial = "ALFA RENTING S.A.S." },
                    Total = 2,
                    Pagina = 1,
                    Tamano = 10,
                };
                r.Resoluciones.Add(new ResolucionNit { Id = Guid.Empty.ToString(), Numero = "9485", Fecha = "2016-08-07", Valor = "250.50" });
                r.Resoluciones.Add(new ResolucionNit { Id = Guid.Empty.ToString(), Numero = "9486" });
                return Llamada(r);
            });

        var pagina = await new GrpcComparendosListadosClient(grpc, NullLogger<GrpcComparendosListadosClient>.Instance)
            .ListResolutionsAsync(Empresa, NitUno, 1, 10, null, TestContext.Current.CancellationToken);

        pagina.Items[0].Value.Should().Be(250.50m);
        pagina.Items[1].Value.Should().BeNull();
        pagina.Items[1].Date.Should().BeNull();
    }

    [Fact]
    public async Task HU14758_AC6_ClienteGrpc_NotFound_EsNitNoEncontrado()
    {
        var grpc = Substitute.For<ComparendosService.ComparendosServiceClient>();
        grpc.ListarComparendosPorNitAsync(Arg.Any<ListarComparendosPorNitRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(_ => Falla<ListarComparendosPorNitResponse>(StatusCode.NotFound));

        var act = () => new GrpcComparendosListadosClient(grpc, NullLogger<GrpcComparendosListadosClient>.Instance).ListComparendosAsync(Empresa, NitUno, 1, 10, null, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<ComparendosNitNotFoundException>();
    }

    [Theory]
    [InlineData(StatusCode.Unavailable)]
    [InlineData(StatusCode.DeadlineExceeded)]
    [InlineData(StatusCode.PermissionDenied)]
    [InlineData(StatusCode.Unauthenticated)]
    public async Task HU14758_AC7_ClienteGrpc_CualquierOtroFallo_SaleComoComparendosNoDisponible(StatusCode codigo)
    {
        var grpc = Substitute.For<ComparendosService.ComparendosServiceClient>();
        grpc.ListarResolucionesPorNitAsync(Arg.Any<ListarResolucionesPorNitRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(_ => Falla<ListarResolucionesPorNitResponse>(codigo));

        var act = () => new GrpcComparendosListadosClient(grpc, NullLogger<GrpcComparendosListadosClient>.Instance).ListResolutionsAsync(Empresa, NitUno, 1, 10, null, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<ComparendosUnavailableException>();
    }

    [Fact]
    public async Task HU14758_AC7_ClienteGrpc_RespuestaMalFormada_EsComparendosNoDisponible()
    {
        var grpc = Substitute.For<ComparendosService.ComparendosServiceClient>();
        grpc.ListarComparendosPorNitAsync(Arg.Any<ListarComparendosPorNitRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(_ => Llamada(new ListarComparendosPorNitResponse { Nit = new MetricasNitCabecera { NitId = "no-es-uuid" } }));

        var act = () => new GrpcComparendosListadosClient(grpc, NullLogger<GrpcComparendosListadosClient>.Instance).ListComparendosAsync(Empresa, NitUno, 1, 10, null, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<ComparendosUnavailableException>();
    }

    [Fact]
    public async Task HU14758_AC7_SinDireccionDeComparendos_LosListadosQuedanApagados_ConElMismoError()
    {
        var servicios = new ServiceCollection();
        servicios.AddComparendosRemoto(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build());
        using var proveedor = servicios.BuildServiceProvider();

        var act = () => proveedor.GetRequiredService<IComparendosNitListingsClient>().ListComparendosAsync(Empresa, NitUno, 1, 10, null, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<ComparendosUnavailableException>().WithMessage("*Comparendos:Remoto:Address*");
    }

    [Fact]
    public void HU14758_ConDireccion_RegistraElClienteGrpcDeListados()
    {
        var servicios = new ServiceCollection();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Comparendos:Remoto:Address"] = "http://core-comparendos:8086",
            ["Platform:ServiceClient:TokenEndpoint"] = "http://gateway/connect/token",
            ["Platform:ServiceClient:ClientId"] = "svc-tramites",
            ["Platform:ServiceClient:ClientSecret"] = "secreto",
        }).Build();

        servicios.AddComparendosRemoto(config);

        servicios.Any(d => d.ServiceType == typeof(IComparendosNitListingsClient) && d.ImplementationType == typeof(GrpcComparendosListadosClient)).Should().BeTrue();
    }
}
