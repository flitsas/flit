using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Flit.Flotas.Api;
using Flit.Flotas.Api.Plataforma;
using Flit.Identidad.Grpc.V1;
using Flit.Platform.Sdk.Tenancy;
using FluentAssertions;
using Grpc.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Flit.Flotas.Tests.Plataforma;

/// <summary>
/// ADR-0074 / ADR-0102 — guard de suscripción de Flotas: toda ruta bajo <see cref="Program.Prefijo"/> pregunta si la compañía
/// del token tiene Flotas activo y, si no o si no se puede saber (Identidad caída, sin Identidad configurada), responde 403
/// <c>PRODUCTO_NO_HABILITADO</c>. La salud no pasa por el guard. No necesitan Postgres.
/// </summary>
public sealed class GuardSuscripcionTests
{
    private const string Ruta = Program.Prefijo + "/estado";

    [Fact]
    public async Task Producto_suspendido_responde_403_con_el_literal_del_contrato()
    {
        var ct = TestContext.Current.CancellationToken;
        var empresa = Guid.NewGuid();
        await using var host = await Servidor(new ProductosDePrueba(), empresa);

        var respuesta = await host.Cliente.GetAsync(Ruta, ct);

        respuesta.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var cuerpo = JsonDocument.Parse(await respuesta.Content.ReadAsStringAsync(ct));
        cuerpo.RootElement.GetProperty("code").GetString().Should().Be("PRODUCTO_NO_HABILITADO");
        cuerpo.RootElement.GetProperty("error").GetString().Should().Be("Flotas no está activo para tu compañía.");
    }

    [Fact]
    public async Task Producto_activo_deja_pasar_y_pregunta_en_cada_peticion()
    {
        var ct = TestContext.Current.CancellationToken;
        var empresa = Guid.NewGuid();
        var productos = new ProductosDePrueba();
        productos.Encender(empresa);
        await using var host = await Servidor(productos, empresa);

        (await host.Cliente.GetAsync(Ruta, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await host.Cliente.GetAsync(Ruta, ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        productos.Consultas.Should().Be(2, "la suscripción se verifica en cada petición de negocio");
    }

    [Fact]
    public async Task Sin_empresa_en_el_token_niega()
    {
        var ct = TestContext.Current.CancellationToken;
        var productos = new ProductosDePrueba();
        await using var host = await Servidor(productos, empresa: null);

        (await host.Cliente.GetAsync(Ruta, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        productos.Consultas.Should().Be(0, "sin compañía no hay a quién preguntar");
    }

    [Fact]
    public async Task Super_admin_pasa_sin_preguntar()
    {
        var ct = TestContext.Current.CancellationToken;
        var productos = new ProductosDePrueba();
        await using var host = await Servidor(productos, Guid.NewGuid(), superAdmin: true);

        (await host.Cliente.GetAsync(Ruta, ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        productos.Consultas.Should().Be(0);
    }

    [Fact]
    public async Task La_salud_no_pasa_por_el_guard()
    {
        var ct = TestContext.Current.CancellationToken;
        var productos = new ProductosDePrueba();
        await using var host = await Servidor(productos, Guid.NewGuid());

        (await host.Cliente.GetAsync("/health", ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        productos.Consultas.Should().Be(0);
    }

    [Fact]
    public async Task Identidad_caida_niega_y_la_caida_no_se_cachea_pero_la_respuesta_si()
    {
        var ct = TestContext.Current.CancellationToken;
        var identidad = new IdentidadDePrueba { Error = new RpcException(new Status(StatusCode.Unavailable, "identidad caída")) };
        var productos = identidad.Productos();
        var empresa = Guid.NewGuid();

        (await productos.FlotasHabilitadoAsync(empresa, ct)).Should().BeFalse("si no se puede saber, la respuesta es no");
        identidad.Error = null;
        identidad.Respuesta = ["tramites", ProductosHabilitadosIdentidad.Producto];
        (await productos.FlotasHabilitadoAsync(empresa, ct)).Should().BeTrue("la negación por caída no queda en caché");
        identidad.Error = new RpcException(new Status(StatusCode.Unavailable, "otra vez caída"));
        (await productos.FlotasHabilitadoAsync(empresa, ct)).Should().BeTrue("la respuesta vigente sí queda en caché (caché corta)");

        identidad.Llamadas.Should().Be(2);
        identidad.UltimaEmpresa.Should().Be(empresa.ToString(), "se pregunta por la compañía del token, en la metadata x-flit-tenant-id");
        ProductosHabilitadosIdentidad.Producto.Should().Be("flotas");
    }

    [Fact]
    public async Task Respuesta_sin_flotas_o_error_inesperado_niega()
    {
        var ct = TestContext.Current.CancellationToken;
        var apagado = new IdentidadDePrueba { Respuesta = ["tramites", "impuestos"] };
        var roto = new IdentidadDePrueba { Error = new HttpRequestException("no se pudo obtener el token de servicio") };

        (await apagado.Productos().FlotasHabilitadoAsync(Guid.NewGuid(), ct)).Should().BeFalse("tener otro producto no habilita Flotas");
        (await roto.Productos().FlotasHabilitadoAsync(Guid.NewGuid(), ct)).Should().BeFalse("cualquier fallo al preguntar es no");
    }

    [Fact]
    public async Task Sin_identidad_configurada_niega_por_defecto_y_solo_se_simula_explicitamente()
    {
        var ct = TestContext.Current.CancellationToken;
        var sinNada = new ServiceCollection();
        sinNada.AddSuscripcionFlotas(new ConfigurationBuilder().Build());
        var simulada = new ServiceCollection();
        simulada.AddSuscripcionFlotas(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [GuardSuscripcionExtensions.SimularSuscripcionKey] = "true" }).Build());

        await using var a = sinNada.BuildServiceProvider();
        await using var b = simulada.BuildServiceProvider();

        (await a.GetRequiredService<IProductosHabilitados>().FlotasHabilitadoAsync(Guid.NewGuid(), ct)).Should().BeFalse();
        (await b.GetRequiredService<IProductosHabilitados>().FlotasHabilitadoAsync(Guid.NewGuid(), ct)).Should().BeTrue();
    }

    /// <summary>Pipeline mínimo: un principal fijo (sin JWT), el guard real y la ruta de negocio.</summary>
    private static async Task<ServidorDePrueba> Servidor(ProductosDePrueba productos, Guid? empresa, bool superAdmin = false)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton<IProductosHabilitados>(productos);
        builder.Services.AddSingleton<IPlatformTenantAccessor>(new TenantFijo(new PlatformTenantContext(empresa, superAdmin, IsService: false)));
        var app = builder.Build();
        app.Use((contexto, siguiente) =>
        {
            var claims = new List<Claim> { new("sub", Guid.NewGuid().ToString()) };
            if (superAdmin)
                claims.Add(new Claim("role_code", "SuperAdmin"));
            contexto.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "prueba"));
            return siguiente(contexto);
        });
        app.UseGuardSuscripcion(Program.Prefijo);
        app.MapGet("/health", () => Results.Ok());
        app.MapGet(Ruta, () => Results.Ok());
        await app.StartAsync(TestContext.Current.CancellationToken);
        return new ServidorDePrueba(app);
    }

    private sealed class ServidorDePrueba(WebApplication app) : IAsyncDisposable
    {
        public HttpClient Cliente { get; } = app.GetTestClient();

        public async ValueTask DisposeAsync()
        {
            Cliente.Dispose();
            await app.DisposeAsync();
        }
    }

    private sealed class TenantFijo(PlatformTenantContext contexto) : IPlatformTenantAccessor
    {
        public PlatformTenantContext Current => contexto;
    }

    private sealed class ProductosDePrueba : IProductosHabilitados
    {
        private readonly HashSet<Guid> _encendidas = [];

        public int Consultas { get; private set; }

        public void Encender(Guid empresa) => _encendidas.Add(empresa);

        public Task<bool> FlotasHabilitadoAsync(Guid tenant, CancellationToken ct)
        {
            Consultas++;
            return Task.FromResult(_encendidas.Contains(tenant));
        }
    }
}

/// <summary>Identidad de prueba por gRPC: responde la lista de productos o lanza el error dado, y cuenta las llamadas.</summary>
internal sealed class IdentidadDePrueba : CallInvoker
{
    public Exception? Error { get; set; }

    public IReadOnlyList<string> Respuesta { get; set; } = [ProductosHabilitadosIdentidad.Producto];

    public int Llamadas { get; private set; }

    public string? UltimaEmpresa { get; private set; }

    public ProductosHabilitadosIdentidad Productos() =>
        new(new IdentidadService.IdentidadServiceClient(this), new MemoryCache(new MemoryCacheOptions()), NullLogger<ProductosHabilitadosIdentidad>.Instance);

    public override AsyncUnaryCall<TResponse> AsyncUnaryCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request)
    {
        Llamadas++;
        UltimaEmpresa = options.Headers?.GetValue("x-flit-tenant-id");
        var respuesta = Error is { } error
            ? Task.FromException<TResponse>(error)
            : Task.FromResult((TResponse)(object)new ObtenerProductosHabilitadosResponse { Productos = { Respuesta } });
        return new AsyncUnaryCall<TResponse>(respuesta, Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { });
    }

    public override TResponse BlockingUnaryCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request) =>
        throw new NotSupportedException();

    public override AsyncServerStreamingCall<TResponse> AsyncServerStreamingCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request) =>
        throw new NotSupportedException();

    public override AsyncClientStreamingCall<TRequest, TResponse> AsyncClientStreamingCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options) =>
        throw new NotSupportedException();

    public override AsyncDuplexStreamingCall<TRequest, TResponse> AsyncDuplexStreamingCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options) =>
        throw new NotSupportedException();
}
