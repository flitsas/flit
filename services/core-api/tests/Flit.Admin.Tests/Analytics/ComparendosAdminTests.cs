using System.Net;
using System.Net.Http.Headers;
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
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Analytics;

/// <summary>
/// HU #14778 (Feature #14766, Épica #12553, ADR-0094) — /api/v1/admin/companies/{tenantId}/comparendos/{nits|consultas}: fachada
/// solo SuperAdmin que replica 1:1 las rutas de core-comparendos. Core-comparendos se reemplaza por un doble.
/// </summary>
public sealed class ComparendosAdminTests : IClassFixture<ComparendosAdminTests.Anfitrion>
{
    private static readonly Guid Empresa = Guid.Parse("77777777-7777-7777-7777-777777777777");
    private static readonly Guid SinProducto = Guid.Parse("88888888-8888-8888-8888-888888888888");
    private static readonly Guid Actor = Guid.Parse("0a0b0c0d-1111-4222-8333-444455556666");
    private static readonly Guid NitId = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000009");
    private const string Correo = "superadmin@flitsas.test";

    private readonly Anfitrion _host;

    public ComparendosAdminTests(Anfitrion host)
    {
        _host = host;
        _host.Cliente.Reset();
    }

    public sealed class Anfitrion : HostPorClase
    {
        internal DobleAdmin Cliente { get; } = new();

        protected override WebApplicationFactory<Program> Configurar(WebApplicationFactory<Program> factory) =>
            factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            {
                s.AddScoped<ITenantProductFlags>(_ => new Productos());
                s.AddScoped<IComparendosAdminClient>(_ => Cliente);
            }));
    }

    private sealed class Productos : ITenantProductFlags
    {
        public Task<TenantProductFlags> GetAsync(Guid tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TenantProductFlags(Tramites: true, Comparendos: tenantId != SinProducto));
    }

    internal sealed record Llamada(string Operacion, Guid Empresa, ComparendosActor Actor, string? Dato = null, string? Cuerpo = null);

    /// <summary>Hace de core-comparendos: anota cada llamada y responde lo que se le programe.</summary>
    internal sealed class DobleAdmin : IComparendosAdminClient
    {
        public List<Llamada> Llamadas { get; } = [];

        public bool Caido { get; set; }

        public ComparendosAdminRespuesta Respuesta { get; set; } = new(200, "[]");

        public void Reset()
        {
            Llamadas.Clear();
            Caido = false;
            Respuesta = new(200, "[]");
        }

        private Task<ComparendosAdminRespuesta> Atender(string operacion, Guid empresa, ComparendosActor actor, string? dato = null, string? cuerpo = null)
        {
            Llamadas.Add(new Llamada(operacion, empresa, actor, dato, cuerpo));
            return Caido ? throw new ComparendosUnavailableException("simulado") : Task.FromResult(Respuesta);
        }

        public Task<ComparendosAdminRespuesta> ListarNitsAsync(Guid tenantId, ComparendosActor actor, string? buscar, bool? activo, CancellationToken ct) =>
            Atender("ListarNits", tenantId, actor, $"{buscar}|{activo}");

        public Task<ComparendosAdminRespuesta> CrearNitAsync(Guid tenantId, ComparendosActor actor, string json, CancellationToken ct) => Atender("CrearNit", tenantId, actor, null, json);

        public Task<ComparendosAdminRespuesta> EditarNitAsync(Guid tenantId, ComparendosActor actor, Guid nitId, string json, CancellationToken ct) =>
            Atender("EditarNit", tenantId, actor, nitId.ToString(), json);

        public Task<ComparendosAdminRespuesta> EliminarNitAsync(Guid tenantId, ComparendosActor actor, Guid nitId, CancellationToken ct) => Atender("EliminarNit", tenantId, actor, nitId.ToString());

        public Task<ComparendosAdminRespuesta> ObtenerConsultasAsync(Guid tenantId, ComparendosActor actor, CancellationToken ct) => Atender("ObtenerConsultas", tenantId, actor);

        public Task<ComparendosAdminRespuesta> GuardarCanalConsultaAsync(Guid tenantId, ComparendosActor actor, string canal, string json, CancellationToken ct) =>
            Atender("GuardarCanalConsulta", tenantId, actor, canal, json);

        public Task<ComparendosAdminRespuesta> ActivarConsultasAsync(Guid tenantId, ComparendosActor actor, CancellationToken ct) => Atender("ActivarConsultas", tenantId, actor);

        public Task<ComparendosAdminRespuesta> PausarConsultasAsync(Guid tenantId, ComparendosActor actor, CancellationToken ct) => Atender("PausarConsultas", tenantId, actor);
    }

    private static string Url(Guid empresa, string resto) => $"/api/v1/admin/companies/{empresa}/comparendos/{resto}";

    private static string SuperAdmin() => TestTokenFactory.CreateSuperAdminToken(Actor, Correo);

    private async Task<(HttpStatusCode Status, string Body, HttpResponseMessage Response)> EnviarAsync(HttpMethod metodo, string url, string? token, string? cuerpo = null)
    {
        var client = _host.Factory.CreateClient();
        using var request = new HttpRequestMessage(metodo, url);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (cuerpo is not null)
        {
            request.Content = new StringContent(cuerpo, Encoding.UTF8, "application/json");
        }

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), response);
    }

    // ── AC3: las ocho rutas pasan datos y respuesta 1:1 ───────────────────────────────────────────────────────

    [Fact]
    public async Task HU14778_AC3_Nits_ListarCrearEditarYEliminar_PasanCuerpoYRespuestaTalCual()
    {
        var lista = """[{"id":"aaaaaaaa-0000-4000-8000-000000000009","tipoDocumento":"NIT","numeroBase":"900123456","numero":"900123456-7","activo":true}]""";
        _host.Cliente.Respuesta = new(200, lista);
        var (status, body, _) = await EnviarAsync(HttpMethod.Get, Url(Empresa, "nits?buscar=900&activo=true"), SuperAdmin());
        status.Should().Be(HttpStatusCode.OK);
        body.Should().Be(lista);
        _host.Cliente.Llamadas.Should().ContainSingle().Which.Should().Be(new Llamada("ListarNits", Empresa, new ComparendosActor(Actor, Correo), "900|True"));

        _host.Cliente.Reset();
        var creado = """{"id":"aaaaaaaa-0000-4000-8000-000000000009","numeroBase":"900123456"}""";
        _host.Cliente.Respuesta = new(201, creado);
        var (statusCrear, bodyCrear, respuesta) = await EnviarAsync(HttpMethod.Post, Url(Empresa, "nits"), SuperAdmin(), """{"numero":"900123456-7","nombreTitular":"ALFA"}""");
        statusCrear.Should().Be(HttpStatusCode.Created);
        bodyCrear.Should().Be(creado);
        respuesta.Headers.Location!.ToString().Should().EndWith($"/comparendos/nits/{NitId}");
        _host.Cliente.Llamadas.Should().ContainSingle().Which.Cuerpo.Should().Be("""{"numero":"900123456-7","nombreTitular":"ALFA"}""");

        _host.Cliente.Reset();
        _host.Cliente.Respuesta = new(200, """{"id":"x","activo":false}""");
        var (statusEditar, _, _) = await EnviarAsync(HttpMethod.Patch, Url(Empresa, $"nits/{NitId}"), SuperAdmin(), """{"activo":false}""");
        statusEditar.Should().Be(HttpStatusCode.OK);
        _host.Cliente.Llamadas.Should().ContainSingle().Which.Should().Be(new Llamada("EditarNit", Empresa, new ComparendosActor(Actor, Correo), NitId.ToString(), """{"activo":false}"""));

        _host.Cliente.Reset();
        _host.Cliente.Respuesta = new(204, string.Empty);
        var (statusEliminar, bodyEliminar, _) = await EnviarAsync(HttpMethod.Delete, Url(Empresa, $"nits/{NitId}"), SuperAdmin());
        statusEliminar.Should().Be(HttpStatusCode.NoContent);
        bodyEliminar.Should().BeEmpty();
        _host.Cliente.Llamadas.Should().ContainSingle().Which.Should().Be(new Llamada("EliminarNit", Empresa, new ComparendosActor(Actor, Correo), NitId.ToString()));
    }

    [Fact]
    public async Task HU14778_AC3_Consultas_ObtenerGuardarCanalActivarYPausar_PasanDatosYRespuesta()
    {
        var vista = """{"estado":"Borrador","canales":[],"proveedores":[],"productoHabilitado":true}""";
        _host.Cliente.Respuesta = new(200, vista);
        var (status, body, _) = await EnviarAsync(HttpMethod.Get, Url(Empresa, "consultas"), SuperAdmin());
        (status, body).Should().Be((HttpStatusCode.OK, vista));

        _host.Cliente.Reset();
        _host.Cliente.Respuesta = new(204, string.Empty);
        const string canal = """{"encendido":true,"proveedor":"verifik","modo":"HorasFijas","horas":["07:00"],"soloDiasHabiles":true}""";
        (await EnviarAsync(HttpMethod.Put, Url(Empresa, "consultas/canales/SimitNit"), SuperAdmin(), canal)).Status.Should().Be(HttpStatusCode.NoContent);
        (await EnviarAsync(HttpMethod.Post, Url(Empresa, "consultas/activar"), SuperAdmin())).Status.Should().Be(HttpStatusCode.NoContent);
        (await EnviarAsync(HttpMethod.Post, Url(Empresa, "consultas/pausar"), SuperAdmin())).Status.Should().Be(HttpStatusCode.NoContent);

        var actor = new ComparendosActor(Actor, Correo);
        _host.Cliente.Llamadas.Should().Equal(
            new Llamada("GuardarCanalConsulta", Empresa, actor, "SimitNit", canal),
            new Llamada("ActivarConsultas", Empresa, actor),
            new Llamada("PausarConsultas", Empresa, actor));
    }

    [Theory]
    [InlineData(400, """{"code":"CUERPO_INVALIDO","error":"El cuerpo de la petición no es un JSON válido."}""")]
    [InlineData(404, """{"code":"NO_ENCONTRADO","error":"El NIT no existe o no es de tu empresa."}""")]
    [InlineData(409, """{"code":"YA_MONITOREADO","error":"NIT 900123456 ya está registrado."}""")]
    [InlineData(422, """{"code":"DV_INVALIDO","error":"El dígito de verificación de 900123456 es 7, no 0."}""")]
    public async Task HU14778_AC3_ErroresDeNegocio_SeTraducenConSuMismoEstadoYCodigo(int estado, string cuerpo)
    {
        _host.Cliente.Respuesta = new(estado, cuerpo);

        var (status, body, respuesta) = await EnviarAsync(HttpMethod.Post, Url(Empresa, "nits"), SuperAdmin(), """{"numero":"900123456-0"}""");

        ((int)status).Should().Be(estado);
        body.Should().Be(cuerpo);
        respuesta.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
    }

    [Fact]
    public async Task HU14778_AC3_UnCuerpoQueNoEsJson_Recibe400_SinLlamarAComparendos()
    {
        var (status, body, _) = await EnviarAsync(HttpMethod.Post, Url(Empresa, "nits"), SuperAdmin(), "{no es json");

        status.Should().Be(HttpStatusCode.BadRequest);
        JsonDocument.Parse(body).RootElement.GetProperty("code").GetString().Should().Be("CUERPO_INVALIDO");
        _host.Cliente.Llamadas.Should().BeEmpty();
    }

    [Fact]
    public async Task HU14778_AC3_SinElProducto_Recibe422_ProductoNoHabilitado_SinLlamarAComparendos()
    {
        var (status, body, _) = await EnviarAsync(HttpMethod.Get, Url(SinProducto, "nits"), SuperAdmin());

        status.Should().Be(HttpStatusCode.UnprocessableEntity);
        JsonDocument.Parse(body).RootElement.GetProperty("code").GetString().Should().Be("PRODUCTO_NO_HABILITADO");
        _host.Cliente.Llamadas.Should().BeEmpty();
    }

    [Theory]
    [InlineData("GET", "nits")]
    [InlineData("POST", "nits")]
    [InlineData("PATCH", "nits/aaaaaaaa-0000-4000-8000-000000000009")]
    [InlineData("DELETE", "nits/aaaaaaaa-0000-4000-8000-000000000009")]
    [InlineData("GET", "consultas")]
    [InlineData("PUT", "consultas/canales/SimitNit")]
    [InlineData("POST", "consultas/activar")]
    [InlineData("POST", "consultas/pausar")]
    public async Task HU14778_AC3_SoloElSuperAdmin_ElRestoRecibe403_YSinTokenRecibe401(string metodo, string resto)
    {
        const string cuerpo = "{}";
        var m = new HttpMethod(metodo);

        (await EnviarAsync(m, Url(Empresa, resto), TestTokenFactory.CreateAdminCompanyToken(Empresa), cuerpo)).Status.Should().Be(HttpStatusCode.Forbidden, "AdminCompany de la misma empresa");
        (await EnviarAsync(m, Url(Empresa, resto), TestTokenFactory.CreateOtAdminToken(Empresa), cuerpo)).Status.Should().Be(HttpStatusCode.Forbidden, "admin de un organismo");
        (await EnviarAsync(m, Url(Empresa, resto), null, cuerpo)).Status.Should().Be(HttpStatusCode.Unauthorized);
        _host.Cliente.Llamadas.Should().BeEmpty();
    }

    // ── AC4: el usuario de Trámites viaja a Comparendos ───────────────────────────────────────────────────────

    [Fact]
    public async Task HU14778_AC4_ElActorEsElUsuarioDelToken_NuncaElServicio()
    {
        _host.Cliente.Respuesta = new(204, string.Empty);

        await EnviarAsync(HttpMethod.Post, Url(Empresa, "consultas/activar"), TestTokenFactory.CreateSuperAdminToken(Actor));

        _host.Cliente.Llamadas.Should().ContainSingle().Which.Actor.Should().Be(new ComparendosActor(Actor, null));
    }

    // ── AC6: Comparendos no disponible ────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task HU14778_AC6_ComparendosNoDisponible_ErrorControlado503_ConCodigoEstable()
    {
        _host.Cliente.Caido = true;

        var (status, body, _) = await EnviarAsync(HttpMethod.Get, Url(Empresa, "nits"), SuperAdmin());

        status.Should().Be(HttpStatusCode.ServiceUnavailable);
        var json = JsonDocument.Parse(body).RootElement;
        json.GetProperty("code").GetString().Should().Be("comparendos_unavailable");
        json.GetProperty("title").GetString().Should().Be("Comparendos no disponible");
        json.GetProperty("error").GetString().Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task HU14778_AC6_SinDireccion_NoSeRegistraElClienteGrpcDeAdministracion()
    {
        var servicios = new ServiceCollection();
        servicios.AddComparendosRemoto(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build());
        using var proveedor = servicios.BuildServiceProvider();

        var act = () => proveedor.GetRequiredService<IComparendosAdminClient>().ListarNitsAsync(Empresa, new ComparendosActor(Actor, null), null, null, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<ComparendosUnavailableException>().WithMessage("*Comparendos:Remoto:Address*");
        servicios.Any(d => d.ServiceType == typeof(ComparendosAdminService.ComparendosAdminServiceClient)).Should().BeFalse("apagado por defecto: ni cliente gRPC");
    }

    // ── Cliente gRPC ──────────────────────────────────────────────────────────────────────────────────────────

    private static AsyncUnaryCall<T> Ok<T>(T r) => new(Task.FromResult(r), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => new Metadata(), () => { });

    private static AsyncUnaryCall<T> Falla<T>(StatusCode codigo) => new(
        Task.FromException<T>(new RpcException(new Status(codigo, "x"))), Task.FromResult(new Metadata()), () => new Status(codigo, "x"), () => new Metadata(), () => { });

    [Fact]
    public async Task HU14778_AC1_ClienteGrpc_EnviaEmpresaYActorEnLaMetadata_YDevuelveEstadoYCuerpo()
    {
        var grpc = Substitute.For<ComparendosAdminService.ComparendosAdminServiceClient>();
        Metadata? enviada = null;
        CrearNitRequest? pedido = null;
        grpc.CrearNitAsync(Arg.Any<CrearNitRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(llamada =>
            {
                pedido = llamada.Arg<CrearNitRequest>();
                enviada = llamada.Arg<Metadata>();
                return Ok(new CrearNitResponse { Estado = 201, Json = """{"id":"x"}""" });
            });

        var r = await new GrpcComparendosAdminClient(grpc, NullLogger<GrpcComparendosAdminClient>.Instance)
            .CrearNitAsync(Empresa, new ComparendosActor(Actor, Correo), """{"numero":"1"}""", TestContext.Current.CancellationToken);

        r.Should().Be(new ComparendosAdminRespuesta(201, """{"id":"x"}"""));
        pedido!.Json.Should().Be("""{"numero":"1"}""");
        enviada!.GetValue("x-flit-tenant-id").Should().Be(Empresa.ToString());
        enviada.GetValue("x-flit-actor-id").Should().Be(Actor.ToString());
        enviada.GetValue("x-flit-actor-email").Should().Be(Correo);
    }

    [Fact]
    public void HU14778_AC4_UnCorreoConTildes_NoViajaEnLaMetadata_PeroElIdSi()
    {
        var md = GrpcComparendosAdminClient.Cabeceras(Empresa, new ComparendosActor(Actor, "andrés@flitsas.test"));

        md.GetValue("x-flit-actor-id").Should().Be(Actor.ToString());
        md.GetValue("x-flit-actor-email").Should().BeNull("la metadata gRPC solo admite ASCII");
    }

    [Theory]
    [InlineData(StatusCode.Unavailable)]
    [InlineData(StatusCode.DeadlineExceeded)]
    [InlineData(StatusCode.PermissionDenied)]
    [InlineData(StatusCode.Unauthenticated)]
    [InlineData(StatusCode.InvalidArgument)]
    public async Task HU14778_AC6_ClienteGrpc_CualquierFalloDeLaLlamada_SaleComoComparendosNoDisponible(StatusCode codigo)
    {
        var grpc = Substitute.For<ComparendosAdminService.ComparendosAdminServiceClient>();
        grpc.ListarNitsAsync(Arg.Any<ListarNitsRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>()).Returns(_ => Falla<ListarNitsResponse>(codigo));

        var act = () => new GrpcComparendosAdminClient(grpc, NullLogger<GrpcComparendosAdminClient>.Instance)
            .ListarNitsAsync(Empresa, new ComparendosActor(Actor, null), null, null, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<ComparendosUnavailableException>();
    }

    [Fact]
    public async Task HU14778_AC6_ClienteGrpc_LaCancelacionDelRequest_NoSeConvierteEnNoDisponible()
    {
        var grpc = Substitute.For<ComparendosAdminService.ComparendosAdminServiceClient>();
        grpc.EliminarNitAsync(Arg.Any<EliminarNitRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>()).Returns(_ => Falla<EliminarNitResponse>(StatusCode.Cancelled));

        var act = () => new GrpcComparendosAdminClient(grpc, NullLogger<GrpcComparendosAdminClient>.Instance)
            .EliminarNitAsync(Empresa, new ComparendosActor(Actor, null), NitId, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<RpcException>().Where(e => e.StatusCode == StatusCode.Cancelled);
    }

    [Fact]
    public void HU14778_AC1_ConDireccion_RegistraElClienteGrpcDeAdministracion()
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

        servicios.Any(d => d.ServiceType == typeof(IComparendosAdminClient) && d.ImplementationType == typeof(GrpcComparendosAdminClient)).Should().BeTrue();
        servicios.Any(d => d.ServiceType == typeof(IComparendosMetricsClient) && d.ImplementationType == typeof(GrpcComparendosMetricsClient)).Should().BeTrue();
    }
}
