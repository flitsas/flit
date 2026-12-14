using System.Net;
using System.Text;
using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Seguridad;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>
/// HU #14842 — probar la conexión sin guardar la credencial. El proveedor está simulado con un handler en memoria: estas
/// pruebas no llaman a ningún proveedor real ni a la red.
/// </summary>
public sealed class ProbarConexionTests
{
    private const string Credencial = "k-PRUEBA-987654-credencial-de-prueba";

    private sealed class ProveedorSimulado(Func<HttpRequestMessage, HttpResponseMessage> responde) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Recibidas { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Recibidas.Add(request);
            return Task.FromResult(responde(request));
        }
    }

    private sealed class ProveedorQueFalla(Exception error) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => throw error;
    }

    private sealed class ProbadorEspia : IProbadorConexion
    {
        public int Llamadas { get; private set; }
        public CredencialSecreta? Recibida { get; private set; }

        public Task<ResultadoConexion> ProbarAsync(Uri urlBase, TipoAutenticacion tipo, CredencialSecreta? credencial, CancellationToken ct)
        {
            Llamadas++;
            Recibida = credencial;
            return Task.FromResult(new ResultadoConexion(ResultadoConexionTipo.Conectado, 200, "ok"));
        }
    }

    private static (ProbadorConexionHttp Probador, RegistroCapturado Registro) Crear(HttpMessageHandler handler)
    {
        var registro = new RegistroCapturado();
        var logger = Microsoft.Extensions.Logging.LoggerFactoryExtensions.CreateLogger<ProbadorConexionHttp>(registro.ComoFabrica());
        return (new ProbadorConexionHttp(new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) }, logger), registro);
    }

    private static readonly Uri Url = new("https://api.proveedor.test/");

    [Fact]
    public async Task CredencialValida_ConfirmaLaConexion_YEnviaLaCredencialSegunElTipo()
    {
        var simulado = new ProveedorSimulado(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var (probador, _) = Crear(simulado);

        var apiKey = await probador.ProbarAsync(Url, TipoAutenticacion.ApiKey, new CredencialSecreta(Credencial), TestContext.Current.CancellationToken);
        var bearer = await probador.ProbarAsync(Url, TipoAutenticacion.Bearer, new CredencialSecreta(Credencial), TestContext.Current.CancellationToken);
        var basic = await probador.ProbarAsync(Url, TipoAutenticacion.Basic, new CredencialSecreta("usuario:clave-123"), TestContext.Current.CancellationToken);

        apiKey.Conectado.Should().BeTrue();
        apiKey.EstadoHttp.Should().Be(200);
        bearer.Conectado.Should().BeTrue();
        basic.Conectado.Should().BeTrue();
        simulado.Recibidas[0].Headers.GetValues("X-API-Key").Should().Equal(Credencial);
        simulado.Recibidas[1].Headers.Authorization!.ToString().Should().Be($"Bearer {Credencial}");
        simulado.Recibidas[2].Headers.Authorization!.ToString().Should().Be("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("usuario:clave-123")));
        simulado.Recibidas.Should().OnlyContain(r => r.Method == HttpMethod.Get && r.RequestUri == Url);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, ResultadoConexionTipo.CredencialRechazada)]
    [InlineData(HttpStatusCode.Forbidden, ResultadoConexionTipo.CredencialRechazada)]
    [InlineData(HttpStatusCode.InternalServerError, ResultadoConexionTipo.RespuestaInesperada)]
    [InlineData(HttpStatusCode.NotFound, ResultadoConexionTipo.RespuestaInesperada)]
    public async Task CredencialInvalida_MuestraElError_SinLaCredencialNiElCuerpoDelProveedor(HttpStatusCode estado, ResultadoConexionTipo esperado)
    {
        // El proveedor devuelve en el cuerpo la credencial que le enviaron (algunos la repiten en su error).
        var simulado = new ProveedorSimulado(_ => new HttpResponseMessage(estado) { Content = new StringContent($"{{\"error\":\"clave {Credencial} inválida\"}}") });
        var (probador, registro) = Crear(simulado);

        var r = await probador.ProbarAsync(Url, TipoAutenticacion.ApiKey, new CredencialSecreta(Credencial), TestContext.Current.CancellationToken);

        r.Conectado.Should().BeFalse();
        r.Tipo.Should().Be(esperado);
        r.EstadoHttp.Should().Be((int)estado);
        r.Motivo.Should().NotBeNullOrWhiteSpace().And.NotContain(Credencial);
        registro.Todo.Should().NotContain(Credencial);
    }

    [Fact]
    public async Task ErrorDeRed_LaRespuestaYElLogNoTraenLaCredencial()
    {
        var (probador, registro) = Crear(new ProveedorQueFalla(new HttpRequestException(
            $"No se pudo conectar: GET https://api.proveedor.test/?key={Credencial}",
            new InvalidOperationException($"Authorization: Bearer {Credencial}"))));

        var r = await probador.ProbarAsync(Url, TipoAutenticacion.Bearer, new CredencialSecreta(Credencial), TestContext.Current.CancellationToken);

        r.Tipo.Should().Be(ResultadoConexionTipo.SinRespuesta);
        r.Motivo.Should().NotContain(Credencial);
        registro.Lineas.Should().NotBeEmpty("el error sí se registra, pero redactado");
        registro.Todo.Should().NotContain(Credencial).And.Contain(RedactorSecretos.Marca);
    }

    [Fact]
    public async Task ProveedorQueNoResponde_SeInformaPorTiempoAgotado()
    {
        var (probador, _) = Crear(new ProveedorQueFalla(new TaskCanceledException("timeout")));

        var r = await probador.ProbarAsync(Url, TipoAutenticacion.ApiKey, new CredencialSecreta(Credencial), TestContext.Current.CancellationToken);

        r.Tipo.Should().Be(ResultadoConexionTipo.SinRespuesta);
        r.Motivo.Should().Contain("no respondió");
    }

    [Fact]
    public async Task Handler_CredencialValida_LlamaAlProveedorYConfirma_SinGuardarNada()
    {
        var espia = new ProbadorEspia();
        var handler = new ProbarConexionHandler(espia);

        var r = await handler.EjecutarAsync(new ProbarConexionSolicitud { UrlBase = "https://api.proveedor.test", TipoAutenticacion = "ApiKey", Credencial = Credencial }, TestContext.Current.CancellationToken);

        r.Tipo.Should().Be(ResultadoPruebaTipo.Resultado);
        r.Conexion!.Conectado.Should().BeTrue();
        espia.Llamadas.Should().Be(1);
        espia.Recibida!.Revelar().Should().Be(Credencial);
        typeof(ProbarConexionHandler).GetConstructors().Single().GetParameters().Select(p => p.ParameterType)
            .Should().Equal([typeof(IProbadorConexion)], "el caso de uso no tiene acceso a repositorios ni a la base: no puede guardar la credencial");
    }

    [Theory]
    [InlineData("no-es-url", "ApiKey", Credencial, "urlBase")]
    [InlineData("ftp://api.proveedor.test", "ApiKey", Credencial, "urlBase")]
    [InlineData("https://usuario:clave@api.proveedor.test", "ApiKey", Credencial, "urlBase")]
    [InlineData("https://api.proveedor.test/?apikey=abc", "ApiKey", Credencial, "urlBase")]
    [InlineData("https://api.proveedor.test", "Inventado", Credencial, "tipoAutenticacion")]
    [InlineData("https://api.proveedor.test", "ApiKey", null, "credencial")]
    [InlineData("https://api.proveedor.test", "Bearer", "corta", "credencial")]
    public async Task DatosInvalidos_NoLlamanAlProveedor_YNoRepitenLaCredencial(string url, string tipo, string? credencial, string campo)
    {
        var espia = new ProbadorEspia();

        var r = await new ProbarConexionHandler(espia).EjecutarAsync(
            new ProbarConexionSolicitud { UrlBase = url, TipoAutenticacion = tipo, Credencial = credencial }, TestContext.Current.CancellationToken);

        r.Tipo.Should().Be(ResultadoPruebaTipo.Invalido);
        r.Errores.Should().ContainKey(campo);
        espia.Llamadas.Should().Be(0);
        string.Join(' ', r.Errores.SelectMany(e => e.Value)).Should().NotContain(Credencial);
    }

    [Fact]
    public void LaSolicitud_NoMuestraLaCredencialAlConvertirseEnTexto()
    {
        var s = new ProbarConexionSolicitud { UrlBase = "https://api.proveedor.test", TipoAutenticacion = "ApiKey", Credencial = Credencial };

        s.ToString().Should().NotContain(Credencial);
    }

    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("::1", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.16.0.5", false)]
    [InlineData("172.32.0.5", true)]
    [InlineData("192.168.1.10", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("::ffff:10.0.0.1", false)]
    [InlineData("8.8.8.8", true)]
    [InlineData("2606:4700:4700::1111", true)]
    public void GuardaDestino_SoloDejaPasarDireccionesPublicas(string ip, bool publica) =>
        GuardaDestino.EsPublica(IPAddress.Parse(ip)).Should().Be(publica);
}
