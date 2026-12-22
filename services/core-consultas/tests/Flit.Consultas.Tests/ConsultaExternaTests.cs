using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Flit.Consultas.Api.ConsultaExterna;
using Flit.Consultas.Api.Persistence;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Flit.Consultas.Tests;

/// <summary>Épica #14780, opción B — armado de la petición, cifrado por empresa y handler de la consulta externa (sin base ni red).</summary>
public sealed class ConsultaExternaTests
{
    private static readonly Uri Url = new("https://api.proveedor.test/v1/consulta");
    private static readonly Guid Empresa = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Proveedor = Guid.Parse("22222222-2222-4222-8222-222222222222");

    private static CifradorCredencialesExternas Cifrador()
    {
        var llave = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Consultas:Credenciales:Llaves:1"] = llave })
            .Build();
        return new CifradorCredencialesExternas(config);
    }

    // ---- Armado de la petición ----

    [Fact]
    public void ParametrosEnLaUrlSeEscribenYRespetanLaConsultaExistente()
    {
        var url = new Uri("https://api.proveedor.test/v1/consulta?version=2");
        var peticion = ArmadoPeticion.Construir(url, "GET", [new ParametroEnvio("placa", "ABC123", EnUrl: true)], TipoAutenticacionExterna.Ninguna, null);

        peticion.Method.Should().Be(HttpMethod.Get);
        peticion.RequestUri!.Query.Should().Be("?version=2&placa=ABC123");
        peticion.Content.Should().BeNull();
    }

    [Fact]
    public async Task ParametrosEnElCuerpoVanComoJsonConPost()
    {
        var peticion = ArmadoPeticion.Construir(Url, "POST", [new ParametroEnvio("cedula", "123456789", EnUrl: false)], TipoAutenticacionExterna.Ninguna, null);

        peticion.Method.Should().Be(HttpMethod.Post);
        var cuerpo = await peticion.Content!.ReadAsStringAsync(TestContext.Current.CancellationToken);
        cuerpo.Should().Be("{\"cedula\":\"123456789\"}");
        peticion.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
    }

    [Fact]
    public void ParametrosEnElCuerpoConGetSeRechazan()
    {
        var accion = () => ArmadoPeticion.Construir(Url, "GET", [new ParametroEnvio("cedula", "1", EnUrl: false)], TipoAutenticacionExterna.Ninguna, null);

        accion.Should().Throw<ArgumentException>().WithMessage("*requieren método POST*");
    }

    [Fact]
    public void ApiKeyVaEnEncabezadoPropio()
    {
        var peticion = ArmadoPeticion.Construir(Url, "GET", [], TipoAutenticacionExterna.ApiKey, "clave-de-prueba");

        peticion.Headers.GetValues("X-API-Key").Should().ContainSingle().Which.Should().Be("clave-de-prueba");
        peticion.Headers.Authorization.Should().BeNull();
    }

    [Fact]
    public void BearerYOAuth2VanComoAuthorization()
    {
        var bearer = ArmadoPeticion.Construir(Url, "GET", [], TipoAutenticacionExterna.Bearer, "token-x");
        var oauth = ArmadoPeticion.Construir(Url, "GET", [], TipoAutenticacionExterna.OAuth2, "token-y");

        bearer.Headers.Authorization.Should().BeEquivalentTo(new AuthenticationHeaderValue("Bearer", "token-x"));
        oauth.Headers.Authorization.Should().BeEquivalentTo(new AuthenticationHeaderValue("Bearer", "token-y"));
    }

    [Fact]
    public void BasicCodificaUsuarioYClaveEnBase64()
    {
        var peticion = ArmadoPeticion.Construir(Url, "GET", [], TipoAutenticacionExterna.Basic, "usuario:clave");

        peticion.Headers.Authorization!.Scheme.Should().Be("Basic");
        Encoding.UTF8.GetString(Convert.FromBase64String(peticion.Headers.Authorization.Parameter!)).Should().Be("usuario:clave");
    }

    [Fact]
    public void BasicSinDosPuntosSeRechaza()
    {
        var accion = () => ArmadoPeticion.Construir(Url, "GET", [], TipoAutenticacionExterna.Basic, "sinseparador");

        accion.Should().Throw<ArgumentException>().WithMessage("*usuario:clave*");
    }

    [Fact]
    public void NingunaAutenticacionNoAgregaEncabezados()
    {
        var peticion = ArmadoPeticion.Construir(Url, "GET", [], TipoAutenticacionExterna.Ninguna, null);

        peticion.Headers.Authorization.Should().BeNull();
        peticion.Headers.Contains("X-API-Key").Should().BeFalse();
    }

    // ---- Cifrado por empresa ----

    [Fact]
    public void LaCredencialCifradaSeAbreSoloConLaMismaEmpresaYProveedor()
    {
        var cifrador = Cifrador();
        var cifrada = cifrador.Cifrar("secreto-de-empresa", Empresa, Proveedor);

        cifrador.Descifrar(cifrada, Empresa, Proveedor).Should().Be("secreto-de-empresa");
        var otraEmpresa = () => cifrador.Descifrar(cifrada, Guid.NewGuid(), Proveedor);
        otraEmpresa.Should().Throw<CryptographicException>();
    }

    // ---- Handler (sin red ni base) ----

    [Fact]
    public async Task SinCredencialNoSaleNiSeMide()
    {
        var repo = new RepositorioFalso();
        var envio = new EnvioFalso();
        var handler = new ConsultaExternaHandler(repo, Cifrador(), envio, TimeProvider.System);

        var respuesta = await handler.EjecutarAsync(Solicitud(TipoAutenticacionExterna.ApiKey), TestContext.Current.CancellationToken);

        respuesta.Exitosa.Should().BeFalse();
        respuesta.Mensaje.Should().Be("Su compañía no tiene credencial configurada para este proveedor. Contacte a FLIT.");
        envio.Llamadas.Should().Be(0);
        repo.Consumos.Should().BeEmpty();
    }

    [Fact]
    public async Task ConCredencialLlamaAlProveedorConLaCredencialDeLaEmpresaYMide()
    {
        var cifrador = Cifrador();
        var repo = new RepositorioFalso();
        repo.Credencial = cifrador.Cifrar("clave-de-empresa", Empresa, Proveedor);
        var envio = new EnvioFalso { Respuesta = new RespuestaEnvioExterno(true, 200, "{\"ok\":true}") };
        var handler = new ConsultaExternaHandler(repo, cifrador, envio, TimeProvider.System);

        var respuesta = await handler.EjecutarAsync(Solicitud(TipoAutenticacionExterna.ApiKey), TestContext.Current.CancellationToken);

        respuesta.Exitosa.Should().BeTrue();
        respuesta.Cuerpo.Should().Be("{\"ok\":true}");
        envio.UltimoEncabezadoClave.Should().Be("clave-de-empresa");
        repo.Consumos.Should().ContainSingle().Which.Should().Match<ConsumoConsulta>(c =>
            c.TenantId == Empresa && c.Producto == "iruc" && c.Fuente == "consulta_externa" && c.Resultado == "ok" && c.Proveedor == Proveedor.ToString("D"));
    }

    [Fact]
    public async Task FalloDelProveedorSeMideComoErrorYNoDevuelveCuerpo()
    {
        var cifrador = Cifrador();
        var repo = new RepositorioFalso { Credencial = cifrador.Cifrar("clave-de-empresa", Empresa, Proveedor) };
        var envio = new EnvioFalso { Respuesta = new RespuestaEnvioExterno(false, 500, string.Empty) };
        var handler = new ConsultaExternaHandler(repo, cifrador, envio, TimeProvider.System);

        var respuesta = await handler.EjecutarAsync(Solicitud(TipoAutenticacionExterna.ApiKey), TestContext.Current.CancellationToken);

        respuesta.Exitosa.Should().BeFalse();
        respuesta.EstadoHttp.Should().Be(500);
        repo.Consumos.Should().ContainSingle().Which.Resultado.Should().Be("error");
    }

    [Fact]
    public async Task ProveedorSinAutenticacionNoBuscaCredencial()
    {
        var repo = new RepositorioFalso();
        var envio = new EnvioFalso { Respuesta = new RespuestaEnvioExterno(true, 200, "[]") };
        var handler = new ConsultaExternaHandler(repo, Cifrador(), envio, TimeProvider.System);

        var respuesta = await handler.EjecutarAsync(Solicitud(TipoAutenticacionExterna.Ninguna), TestContext.Current.CancellationToken);

        respuesta.Exitosa.Should().BeTrue();
        envio.Llamadas.Should().Be(1);
    }

    private static SolicitudConsultaExterna Solicitud(TipoAutenticacionExterna tipo, string? credencialPrueba = null) => new()
    {
        CredencialPrueba = credencialPrueba,
        TenantId = Empresa,
        Usuario = "usuario@empresa.test",
        ProveedorId = Proveedor,
        UrlBase = Url,
        Tipo = tipo,
        Metodo = "GET",
        Parametros = [new ParametroEnvio("placa", "ABC123", EnUrl: true)],
        Dato = "ABC123",
    };

    [Fact]
    public async Task SinCredencialDeEmpresa_UsaLaDelProveedorConfiguradaPorFlit()
    {
        var cifrador = Cifrador();
        var repo = new RepositorioFalso();
        repo.PorTenant[ConsultaExternaHandler.CredencialDelProveedor] = cifrador.Cifrar("clave-del-proveedor", ConsultaExternaHandler.CredencialDelProveedor, Proveedor);
        var envio = new EnvioFalso { Respuesta = new RespuestaEnvioExterno(true, 200, "{\"ok\":true}") };
        var handler = new ConsultaExternaHandler(repo, cifrador, envio, TimeProvider.System);

        var respuesta = await handler.EjecutarAsync(Solicitud(TipoAutenticacionExterna.ApiKey), TestContext.Current.CancellationToken);

        respuesta.Exitosa.Should().BeTrue();
        envio.UltimoEncabezadoClave.Should().Be("clave-del-proveedor");
    }

    [Fact]
    public async Task LaCredencialDeLaEmpresaGana_SobreLaDelProveedor()
    {
        var cifrador = Cifrador();
        var repo = new RepositorioFalso();
        repo.PorTenant[ConsultaExternaHandler.CredencialDelProveedor] = cifrador.Cifrar("clave-del-proveedor", ConsultaExternaHandler.CredencialDelProveedor, Proveedor);
        repo.PorTenant[Empresa] = cifrador.Cifrar("clave-de-empresa", Empresa, Proveedor);
        var envio = new EnvioFalso { Respuesta = new RespuestaEnvioExterno(true, 200, "{\"ok\":true}") };
        var handler = new ConsultaExternaHandler(repo, cifrador, envio, TimeProvider.System);

        await handler.EjecutarAsync(Solicitud(TipoAutenticacionExterna.ApiKey), TestContext.Current.CancellationToken);

        envio.UltimoEncabezadoClave.Should().Be("clave-de-empresa");
    }

    [Fact]
    public async Task ConCredencialDePrueba_LaUsaSinBuscarNiGuardarLaCredencial()
    {
        var repo = new RepositorioFalso();
        repo.PorTenant[Empresa] = [1, 2, 3];
        var envio = new EnvioFalso { Respuesta = new RespuestaEnvioExterno(true, 200, "{}") };
        var handler = new ConsultaExternaHandler(repo, Cifrador(), envio, TimeProvider.System);
        var solicitud = Solicitud(TipoAutenticacionExterna.ApiKey, "llave-de-prueba-secreta");

        var respuesta = await handler.EjecutarAsync(solicitud, TestContext.Current.CancellationToken);

        respuesta.Exitosa.Should().BeTrue();
        envio.UltimoEncabezadoClave.Should().Be("llave-de-prueba-secreta");
        repo.Lecturas.Should().Be(0);
        repo.Guardados.Should().Be(0);
        respuesta.ToString().Should().NotContain("llave-de-prueba-secreta");
        solicitud.ToString().Should().NotContain("llave-de-prueba-secreta");
    }

    private sealed class RepositorioFalso : IConsultaExternaRepositorio
    {
        public byte[]? Credencial { get; set; }
        public int Lecturas { get; private set; }
        public int Guardados { get; private set; }
        /// <summary>Credenciales por tenant (si hay alguna, reemplaza a <see cref="Credencial"/>).</summary>
        public Dictionary<Guid, byte[]> PorTenant { get; } = [];
        public List<ConsumoConsulta> Consumos { get; } = [];

        public Task<byte[]?> ObtenerCredencialAsync(Guid tenantId, Guid proveedorId, CancellationToken ct)
        {
            Lecturas++;
            return Task.FromResult(PorTenant.Count > 0 ? (PorTenant.TryGetValue(tenantId, out var c) ? c : null) : Credencial);
        }

        public Task GuardarCredencialAsync(Guid tenantId, Guid proveedorId, byte[] cifrada, string usuario, DateTimeOffset ahora, CancellationToken ct)
        {
            Guardados++;
            Credencial = cifrada;
            PorTenant[tenantId] = cifrada;
            return Task.CompletedTask;
        }

        public Task RegistrarConsumoAsync(ConsumoConsulta consumo, CancellationToken ct)
        {
            Consumos.Add(consumo);
            return Task.CompletedTask;
        }
    }

    private sealed class EnvioFalso : IEnvioProveedorExterno
    {
        public RespuestaEnvioExterno Respuesta { get; set; } = new(false, null, string.Empty);
        public int Llamadas { get; private set; }
        public string? UltimoEncabezadoClave { get; private set; }

        public Task<RespuestaEnvioExterno> EnviarAsync(HttpRequestMessage peticion, CancellationToken ct)
        {
            Llamadas++;
            UltimoEncabezadoClave = peticion.Headers.TryGetValues("X-API-Key", out var valores) ? valores.Single() : null;
            return Task.FromResult(Respuesta);
        }
    }
}
