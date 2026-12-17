using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Flit.Consultas.Api;
using Flit.Consultas.Api.Comparendos;
using Flit.Consultas.Grpc.V1;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Consultas.Tests;

public sealed class ConexionEstadoCuentaFcmHttpTests
{
    private const string RetoValido = """{"error":false,"data":{"question":"0000000000001245"}}""";
    private const string PruebaEsperada = """[{"question":"0000000000001245","time":1700000000,"nonce":101}]""";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null, false)]
    [InlineData("false", false)]
    [InlineData("true", true)]
    public async Task ElFlagSeleccionaLaConexionYDeterminaLaDisponibilidad(string? flag, bool conectado)
    {
        await using var app = CrearApp(flag);

        using var alcance = app.Services.CreateScope();
        var conexion = alcance.ServiceProvider.GetRequiredService<IConexionEstadoCuentaFcm>();
        var proveedor = alcance.ServiceProvider.GetServices<IProveedorComparendos>().OfType<ProveedorFcmSimit>().Single();
        (conexion is ConexionEstadoCuentaFcmHttp).Should().Be(conectado);
        (conexion is ConexionEstadoCuentaFcmNoDisponible).Should().Be(!conectado);
        (proveedor.NoConectado is null).Should().Be(conectado);
    }

    [Fact]
    public async Task ConSmartCloudProxyUrl_LaConsultaFcmSalePorElProxy()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var vistos = new List<string>();
        var servidor = SmartCloudProxyTests.AtenderComoProxy(listener, vistos);
        await using var app = CrearApp("true", $"http://svc:tok@127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}");
        var conexion = app.Services.GetRequiredService<IConexionEstadoCuentaFcm>();

        var act = () => conexion.ConsultarAsync(new(CanalComparendos.SimitPlaca, "ABC123"), Ct);

        await act.Should().ThrowAsync<HttpRequestException>("el proxy de prueba corta el túnel con 502");
        await servidor.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        vistos.Should().HaveCount(2);
        vistos[1].Should().StartWith("CONNECT qxcaptcha.fcm.org.co:443 ").And.Contain("Proxy-Authorization: Basic ");
    }

    [Theory]
    [InlineData(CanalComparendos.SimitPlaca, "ABC123", "consulta", "placa-con-datos")]
    [InlineData(CanalComparendos.SimitIdentificacion, "900123456", "consultaPorInfractor", "nit-con-datos")]
    [InlineData(CanalComparendos.SimitIdentificacion, "9001234568", "consultaPorInfractor", "nit-con-datos")]
    public async Task EnviaLaPruebaDeTrabajoYElCuerpoDelCanal(CanalComparendos canal, string clave, string ruta, string fixture)
    {
        using var http = new FcmFalso((HttpStatusCode.OK, RetoValido), (HttpStatusCode.OK, ProveedorFcmSimitTests.Fixture(fixture)));
        var proveedor = CrearProveedor(http);
        var pedido = new ConsultarComparendosRequest { Canal = canal, Placa = clave, TipoDocumento = "NIT", NumeroDocumento = clave };
        var respuesta = await proveedor.ConsultarAsync(pedido, Ct);

        respuesta.Parciales.Should().ContainSingle(p => p.Resultado == ResultadoFuente.ExitosaConDatos && p.Comparendos.Count == 1);
        http.Pedidos.Should().HaveCount(2);
        http.Pedidos[0].Should().Be(("https://qxcaptcha.fcm.org.co/api.php", "application/x-www-form-urlencoded", "endpoint=question"));
        var consulta = http.Pedidos[1];
        consulta.Url.Should().Be($"https://consultasimit.fcm.org.co/simit/microservices/estado-cuenta-simit/estadocuenta/{ruta}");
        consulta.Tipo.Should().Be("application/json");
        using var json = JsonDocument.Parse(consulta.Cuerpo);
        var cuerpo = json.RootElement;
        var captcha = cuerpo.GetProperty("reCaptchaDTO");
        captcha.GetProperty("response").GetString().Should().Be(PruebaEsperada);
        captcha.GetProperty("consumidor").GetString().Should().Be("1");
        if (canal == CanalComparendos.SimitPlaca)
        {
            cuerpo.GetProperty("filtro").GetString().Should().Be(clave);
        }
        else
        {
            cuerpo.GetProperty("placa").ValueKind.Should().Be(JsonValueKind.Null);
            cuerpo.GetProperty("idTipoDocumento").GetInt32().Should().Be(4);
            cuerpo.GetProperty("numeroDocumento").GetString().Should().Be(clave);
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, RetoValido, TipoErrorFuente.HttpNoExitoso)]
    [InlineData(HttpStatusCode.OK, """{"error":true,"data":{"question":"0000000000001245"}}""", TipoErrorFuente.RespuestaInvalida)]
    [InlineData(HttpStatusCode.OK, """{"data":{"question":"inválida"}}""", TipoErrorFuente.RespuestaInvalida)]
    [InlineData(HttpStatusCode.OK, "<html>Error</html>", TipoErrorFuente.RespuestaInvalida)]
    public async Task RetoFallido_DevuelveErrorSinConsultar(HttpStatusCode estado, string reto, TipoErrorFuente error)
    {
        using var http = new FcmFalso((estado, reto));
        var respuesta = await CrearProveedor(http).ConsultarAsync(PorPlaca(), Ct);

        respuesta.Parciales.Should().ContainSingle(p => p.Resultado == ResultadoFuente.Error && p.TipoError == error);
        respuesta.HttpStatus.Should().Be((int)estado);
        http.Pedidos.Should().ContainSingle();
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, """{"paramEntradaPlaca":true,"multas":[]}""", TipoErrorFuente.HttpNoExitoso)]
    [InlineData(HttpStatusCode.OK, """{"error":true,"paramEntradaPlaca":true,"multas":[]}""", TipoErrorFuente.RespuestaInvalida)]
    [InlineData(HttpStatusCode.OK, "<html>Error</html>", TipoErrorFuente.RespuestaInvalida)]
    public async Task ConsultaFallida_DevuelveErrorAunqueLaListaEsteVacia(HttpStatusCode estado, string cuerpo, TipoErrorFuente error)
    {
        using var http = new FcmFalso((HttpStatusCode.OK, RetoValido), (estado, cuerpo));
        var respuesta = await CrearProveedor(http).ConsultarAsync(PorPlaca(), Ct);

        respuesta.Parciales.Should().ContainSingle(p => p.Resultado == ResultadoFuente.Error && p.TipoError == error && p.Comparendos.Count == 0);
        respuesta.HttpStatus.Should().Be((int)estado);
        respuesta.HasRespuestaCruda.Should().BeFalse();
    }

    [Theory]
    [InlineData("""{"multas":[]}""", ResultadoFuente.Error)]
    [InlineData("""{"error":true,"multas":[]}""", ResultadoFuente.Error)]
    [InlineData("""{"error":true,"paramEntradaPlaca":false,"multas":[]}""", ResultadoFuente.Error)]
    [InlineData("""{"mensaje":"Consulta bloqueada","multas":[]}""", ResultadoFuente.Error)]
    [InlineData("""{"paramEntradaPlaca":null,"multas":[]}""", ResultadoFuente.Error)]
    [InlineData("""{"multas":[{"numeroComparendo":"12345"}]}""", ResultadoFuente.Error)]
    [InlineData("""{"paramEntradaPlaca":false,"multas":[]}""", ResultadoFuente.ExitosaVacia)]
    public async Task Nit_SoloAceptaMultasConLaSenalExplicitaDelCanal(string cuerpo, ResultadoFuente resultado)
    {
        using var http = new FcmFalso((HttpStatusCode.OK, RetoValido), (HttpStatusCode.OK, cuerpo));
        var pedido = new ConsultarComparendosRequest { Canal = CanalComparendos.SimitIdentificacion, TipoDocumento = "NIT", NumeroDocumento = "900123456" };

        var respuesta = await CrearProveedor(http).ConsultarAsync(pedido, Ct);

        var parcial = respuesta.Parciales.Should().ContainSingle().Subject;
        parcial.Resultado.Should().Be(resultado);
        parcial.Comparendos.Should().BeEmpty();
        parcial.TipoError.Should().Be(resultado == ResultadoFuente.Error ? TipoErrorFuente.RespuestaInvalida : TipoErrorFuente.Unspecified);
        respuesta.HttpStatus.Should().Be(200);
    }

    private static ConsultarComparendosRequest PorPlaca() => new() { Canal = CanalComparendos.SimitPlaca, Placa = "ABC123" };

    private static ProveedorFcmSimit CrearProveedor(FcmFalso http) =>
        new(new ConexionEstadoCuentaFcmHttp(http, new RelojFijo()), habilitado: true);

    private sealed class RelojFijo : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);
    }

    private sealed class FcmFalso(params (HttpStatusCode Estado, string Cuerpo)[] respuestas) : HttpMessageHandler, IHttpClientFactory
    {
        public List<(string Url, string Tipo, string Cuerpo)> Pedidos { get; } = [];

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            request.Method.Should().Be(HttpMethod.Post);
            var respuesta = respuestas[Pedidos.Count];
            var contenido = request.Content!;
            Pedidos.Add((request.RequestUri!.AbsoluteUri, contenido.Headers.ContentType!.MediaType!, await contenido.ReadAsStringAsync(ct)));
            return new(respuesta.Estado) { Content = new StringContent(respuesta.Cuerpo) };
        }
    }

    private static Microsoft.AspNetCore.Builder.WebApplication CrearApp(string? flag, string? proxy = null) => Program.Build([], b =>
        {
            b.WebHost.UseTestServer();
            b.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Servicio"] = "Host=127.0.0.1;Database=sin_uso",
                ["Platform:ServiceClient:ClientSecret"] = "secreto",
                ["Platform:ServiceClient:TokenEndpoint"] = "http://core-identity/connect/token",
                ["Platform:Auth:JwksUri"] = "http://core-identity/.well-known/jwks.json",
                ["Platform:Auth:Issuers:0"] = "https://hub.prueba/",
                ["Platform:Messaging:ConnectionString"] = "amqp://flit:x@127.0.0.1:1/",
                ["ImprontaRunt:ApiKey"] = "llave-de-prueba",
                ["Verifik:BearerToken"] = "llave-verifik-de-prueba",
                [ServicioSettings.GrpcPortKey] = "5994",
                ["Comparendos:Fcm:Habilitado"] = flag,
                ["SMARTCLOUD_PROXY_URL"] = proxy,
            });
        });
}
