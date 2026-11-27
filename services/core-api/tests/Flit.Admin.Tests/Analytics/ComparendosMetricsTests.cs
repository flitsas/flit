using System.Net;
using System.Net.Http.Headers;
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
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Analytics;

/// <summary>
/// HU #14762 (Feature #14760, ADR-0094) — GET /api/v1/analytics/comparendos-metrics: flag del producto, regla de tenant del
/// SuperAdmin y error controlado cuando core-comparendos no responde. Core-comparendos se reemplaza por un doble.
/// </summary>
public sealed class ComparendosMetricsTests : IClassFixture<ComparendosMetricsTests.Host>
{
    private const string Url = "/api/v1/analytics/comparendos-metrics";
    private static readonly Guid Empresa = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid OtraEmpresa = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid SinProducto = Guid.Parse("66666666-6666-6666-6666-666666666666");
    private static readonly Guid NitUno = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");

    private readonly Host _host;

    public ComparendosMetricsTests(Host host)
    {
        _host = host;
        _host.Cliente.Reset();
    }

    /// <summary>Hace de <c>platform.tenant_products</c> y de core-comparendos.</summary>
    public sealed class Host : IDisposable
    {
        private readonly WebApplicationFactory<Program> _root = new();

        public DobleComparendos Cliente { get; } = new();

        public WebApplicationFactory<Program> Fabrica { get; }

        public Host()
        {
            Fabrica = _root.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            {
                s.AddScoped<ITenantProductFlags>(_ => new Productos());
                s.AddScoped<Flit.Admin.Application.Companies.Settings.GetComparendosMetrics.IComparendosMetricsClient>(_ => Cliente);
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

    public sealed class DobleComparendos : IComparendosMetricsClient
    {
        public List<Guid> Llamadas { get; } = [];

        public bool Caido { get; set; }

        public void Reset()
        {
            Llamadas.Clear();
            Caido = false;
        }

        public Task<IReadOnlyList<NitComparendosMetrics>> ListByNitAsync(Guid tenantId, CancellationToken cancellationToken = default)
        {
            Llamadas.Add(tenantId);
            if (Caido)
                throw new ComparendosUnavailableException("simulado");
            return Task.FromResult<IReadOnlyList<NitComparendosMetrics>>([new NitComparendosMetrics(NitUno, "NIT", "900111222-7", "ALFA S.A.S.", 750500.50m, 2, 0m, 0)]);
        }
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> GetAsync(string url, string token)
    {
        var client = _host.Fabrica.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        var texto = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return (response.StatusCode, string.IsNullOrWhiteSpace(texto) ? default : JsonDocument.Parse(texto).RootElement);
    }

    [Fact]
    public async Task AC1_ConProductoActivo_DevuelveLosNitsConSusMetricas()
    {
        var (status, body) = await GetAsync(Url, TestTokenFactory.CreateAdminCompanyToken(Empresa));

        status.Should().Be(HttpStatusCode.OK);
        body.GetProperty("moduleEnabled").GetBoolean().Should().BeTrue();
        var item = body.GetProperty("items").EnumerateArray().Single();
        item.GetProperty("nitId").GetGuid().Should().Be(NitUno);
        item.GetProperty("documentType").GetString().Should().Be("NIT");
        item.GetProperty("nit").GetString().Should().Be("900111222-7");
        item.GetProperty("businessName").GetString().Should().Be("ALFA S.A.S.");
        item.GetProperty("comparendosValue").GetDecimal().Should().Be(750500.50m);
        item.GetProperty("comparendosCount").GetInt32().Should().Be(2);
        item.GetProperty("resolutionsValue").GetDecimal().Should().Be(0m);
        item.GetProperty("resolutionsCount").GetInt32().Should().Be(0);
        _host.Cliente.Llamadas.Should().Equal(Empresa);
    }

    [Fact]
    public async Task AC2_SinProducto_ModuloInactivo_SinDatos_YSinLlamarAComparendos()
    {
        var (status, body) = await GetAsync(Url, TestTokenFactory.CreateAdminCompanyToken(SinProducto));

        status.Should().Be(HttpStatusCode.OK);
        body.GetProperty("moduleEnabled").GetBoolean().Should().BeFalse();
        body.GetProperty("items").GetArrayLength().Should().Be(0);
        _host.Cliente.Llamadas.Should().BeEmpty();
    }

    [Fact]
    public async Task AC3_SuperAdmin_ConTenantId_RecibeLasMetricasDeEsaEmpresa()
    {
        var (status, body) = await GetAsync($"{Url}?tenantId={OtraEmpresa}", TestTokenFactory.CreateOtAdminToken(Empresa, "SuperAdmin"));

        status.Should().Be(HttpStatusCode.OK);
        body.GetProperty("moduleEnabled").GetBoolean().Should().BeTrue();
        _host.Cliente.Llamadas.Should().Equal(OtraEmpresa);
    }

    [Fact]
    public async Task AC3_SuperAdmin_SinTenantId_Recibe400()
    {
        var (status, _) = await GetAsync(Url, TestTokenFactory.CreateOtAdminToken(Empresa, "SuperAdmin"));

        status.Should().Be(HttpStatusCode.BadRequest);
        _host.Cliente.Llamadas.Should().BeEmpty();
    }

    [Fact]
    public async Task AC3_UsuarioDeCompania_PidiendoOtraEmpresa_Recibe403()
    {
        var (status, _) = await GetAsync($"{Url}?tenantId={OtraEmpresa}", TestTokenFactory.CreateAdminCompanyToken(Empresa));

        status.Should().Be(HttpStatusCode.Forbidden);
        _host.Cliente.Llamadas.Should().BeEmpty();
    }

    [Theory]
    [InlineData("ot_admin", false)]
    [InlineData("operador_ot", true)]
    [InlineData("gestor_ot", true)]
    public async Task HU14762_UsuarioDeOrganismoDeTransito_Recibe403_SinLlamarAComparendos(string rol, bool porEntidad)
    {
        var token = porEntidad
            ? TestTokenFactory.CreateTokenWithPermissions(rol, Empresa, "TRANSIT_OFFICE", "dashboard.read")
            : TestTokenFactory.CreateOtAdminToken(Empresa, rol);

        var (status, _) = await GetAsync(Url, token);

        status.Should().Be(HttpStatusCode.Forbidden);
        _host.Cliente.Llamadas.Should().BeEmpty();
    }

    [Fact]
    public async Task AC4_ComparendosNoDisponible_ErrorControlado503_ConCodigoEstable()
    {
        _host.Cliente.Caido = true;

        var (status, body) = await GetAsync(Url, TestTokenFactory.CreateAdminCompanyToken(Empresa));

        status.Should().Be(HttpStatusCode.ServiceUnavailable);
        body.GetProperty("code").GetString().Should().Be("comparendos_unavailable");
        body.GetProperty("title").GetString().Should().Be("Comparendos no disponible");
    }

    [Fact]
    public async Task AC4_SinToken_Recibe401()
    {
        var respuesta = await _host.Fabrica.CreateClient().GetAsync(Url, TestContext.Current.CancellationToken);

        respuesta.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ── Cliente gRPC y registro ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC1_ClienteGrpc_EnviaLaEmpresaEnLaMetadata_YMapeaLosDecimales()
    {
        var grpc = Substitute.For<ComparendosService.ComparendosServiceClient>();
        Metadata? enviada = null;
        grpc.ListarMetricasPorNitAsync(Arg.Any<ListarMetricasPorNitRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(llamada =>
            {
                enviada = llamada.Arg<Metadata>();
                var r = new ListarMetricasPorNitResponse();
                r.Nits.Add(new MetricasNit
                {
                    NitId = NitUno.ToString(), TipoDocumento = "NIT", Nit = "900111222-7", RazonSocial = "ALFA S.A.S.",
                    ValorComparendos = "750500.50", CantidadComparendos = 2, ValorResoluciones = "0.00", CantidadResoluciones = 0,
                });
                return Llamada(r);
            });

        var filas = await new GrpcComparendosMetricsClient(grpc, NullLogger<GrpcComparendosMetricsClient>.Instance).ListByNitAsync(Empresa, TestContext.Current.CancellationToken);

        enviada!.GetValue("x-flit-tenant-id").Should().Be(Empresa.ToString());
        filas.Should().ContainSingle().Which.Should().Be(new NitComparendosMetrics(NitUno, "NIT", "900111222-7", "ALFA S.A.S.", 750500.50m, 2, 0m, 0));
    }

    [Theory]
    [InlineData(StatusCode.Unavailable)]
    [InlineData(StatusCode.DeadlineExceeded)]
    [InlineData(StatusCode.PermissionDenied)]
    [InlineData(StatusCode.Unauthenticated)]
    public async Task AC4_ClienteGrpc_CualquierFalloDeLaLlamada_SaleComoComparendosNoDisponible(StatusCode codigo)
    {
        var grpc = Substitute.For<ComparendosService.ComparendosServiceClient>();
        grpc.ListarMetricasPorNitAsync(Arg.Any<ListarMetricasPorNitRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(_ => new AsyncUnaryCall<ListarMetricasPorNitResponse>(
                Task.FromException<ListarMetricasPorNitResponse>(new RpcException(new Status(codigo, "x"))),
                Task.FromResult(new Metadata()), () => new Status(codigo, "x"), () => new Metadata(), () => { }));

        var act = () => new GrpcComparendosMetricsClient(grpc, NullLogger<GrpcComparendosMetricsClient>.Instance).ListByNitAsync(Empresa, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<ComparendosUnavailableException>();
    }

    [Fact]
    public async Task HU14762_ClienteGrpc_LaCancelacionDelRequest_NoSeConvierteEnNoDisponible()
    {
        var grpc = Substitute.For<ComparendosService.ComparendosServiceClient>();
        grpc.ListarMetricasPorNitAsync(Arg.Any<ListarMetricasPorNitRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(_ => new AsyncUnaryCall<ListarMetricasPorNitResponse>(
                Task.FromException<ListarMetricasPorNitResponse>(new RpcException(new Status(StatusCode.Cancelled, "x"))),
                Task.FromResult(new Metadata()), () => new Status(StatusCode.Cancelled, "x"), () => new Metadata(), () => { }));
        var logger = new ListaLogger();

        var act = () => new GrpcComparendosMetricsClient(grpc, logger).ListByNitAsync(Empresa, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<RpcException>().Where(e => e.StatusCode == StatusCode.Cancelled);
        logger.Entradas.Should().BeEmpty("la cancelación del propio request no es una caída de comparendos");
    }

    [Fact]
    public async Task AC4_SinDireccionDeComparendos_ElClienteQuedaApagado_YResponde503Controlado()
    {
        var servicios = new ServiceCollection();
        servicios.AddComparendosRemoto(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build());
        using var proveedor = servicios.BuildServiceProvider();

        var act = () => proveedor.GetRequiredService<IComparendosMetricsClient>().ListByNitAsync(Empresa, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<ComparendosUnavailableException>().WithMessage("*Comparendos:Remoto:Address*");
        servicios.Any(d => d.ServiceType == typeof(ComparendosService.ComparendosServiceClient)).Should().BeFalse("apagado por defecto: ni cliente gRPC");
    }

    [Fact]
    public void AC1_ConDireccion_RegistraElClienteGrpc()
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

        servicios.Any(d => d.ServiceType == typeof(IComparendosMetricsClient) && d.ImplementationType == typeof(GrpcComparendosMetricsClient)).Should().BeTrue();
    }

    private sealed class ListaLogger : Microsoft.Extensions.Logging.ILogger<GrpcComparendosMetricsClient>
    {
        public List<string> Entradas { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entradas.Add(formatter(state, exception));
    }

    private static AsyncUnaryCall<ListarMetricasPorNitResponse> Llamada(ListarMetricasPorNitResponse r) =>
        new(Task.FromResult(r), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => new Metadata(), () => { });
}
