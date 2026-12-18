using System.Net;
using System.Security.Claims;
using System.Text;
using Flit.Iruc.Api.Adjuntos;
using Flit.Iruc.Api.Seguridad;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>HU #15178 (Feature #15177): almacén de adjuntos de IRUC. Solo discos temporales y fakes; nada toca un bucket real.</summary>
public sealed class AlmacenAdjuntosTests : IDisposable
{
    private readonly string _raiz = Path.Combine(Path.GetTempPath(), "flit-iruc-test-" + Guid.NewGuid().ToString("N"));
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n contenido del econtrato \n%%EOF");

    public void Dispose()
    {
        if (Directory.Exists(_raiz))
            Directory.Delete(_raiz, true);
    }

    private IAlmacenAdjuntos Almacen(string? proveedor = "Disco", string env = "Development")
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [AdjuntosRegistro.ClaveProveedor] = proveedor,
            [AdjuntosRegistro.ClaveRuta] = _raiz,
        }).Build();
        var services = new ServiceCollection();
        services.AddAlmacenAdjuntos(cfg, new Entorno(env));
        return services.BuildServiceProvider().GetRequiredService<IAlmacenAdjuntos>();
    }

    [Fact]
    public async Task GuardarYLeer_DevuelveElMismoContenido_YLaClaveLlevaElTenant()
    {
        var ct = TestContext.Current.CancellationToken;
        var almacen = Almacen();
        var tenant = Guid.NewGuid();
        var id = Guid.NewGuid();

        var guardado = await almacen.GuardarEcontratoAsync(tenant, id, Pdf, ct);

        guardado.Referencia.Should().Be($"iruc/{tenant:D}/econtratos/{id:D}");
        guardado.Tamano.Should().Be(Pdf.Length);
        guardado.Sha256.Should().Be(ReglasAdjunto.Huella(Pdf));
        (await almacen.LeerAsync(tenant, guardado.Referencia, ct)).Should().Equal(Pdf);
    }

    [Fact]
    public async Task ElArchivoEnDiscoEstaCifrado()
    {
        var ct = TestContext.Current.CancellationToken;
        var almacen = Almacen();
        var tenant = Guid.NewGuid();
        await almacen.GuardarEcontratoAsync(tenant, Guid.NewGuid(), Pdf, ct);

        var archivo = Directory.GetFiles(_raiz, "*.enc", SearchOption.AllDirectories).Single();
        var bytes = await File.ReadAllBytesAsync(archivo, ct);
        Encoding.ASCII.GetString(bytes).Should().NotContain("%PDF-").And.NotContain("econtrato");
    }

    [Fact]
    public async Task OtroTenant_RecibeNoEncontrado()
    {
        var ct = TestContext.Current.CancellationToken;
        var almacen = Almacen();
        var tenantA = Guid.NewGuid();
        var guardado = await almacen.GuardarEcontratoAsync(tenantA, Guid.NewGuid(), Pdf, ct);

        (await almacen.LeerAsync(Guid.NewGuid(), guardado.Referencia, ct)).Should().BeNull();
        (await almacen.LeerAsync(Guid.Empty, guardado.Referencia, ct)).Should().BeNull();
    }

    [Theory]
    [InlineData("../../etc/passwd")]
    [InlineData("")]
    [InlineData("iruc/x/econtratos/y")]
    public async Task UnaReferenciaAjena_NoSeResuelve(string referencia)
    {
        (await Almacen().LeerAsync(Guid.NewGuid(), referencia, TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact]
    public async Task UnArchivoCopiadoBajoOtraClave_NoSeAbre()
    {
        var ct = TestContext.Current.CancellationToken;
        var almacen = Almacen();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var idA = Guid.NewGuid();
        var idB = Guid.NewGuid();
        await almacen.GuardarEcontratoAsync(a, idA, Pdf, ct);
        var origen = Directory.GetFiles(_raiz, "*.enc", SearchOption.AllDirectories).Single();
        var destino = Path.Combine(_raiz, "iruc", b.ToString("D"), "econtratos", idB.ToString("D") + ".enc");
        Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
        File.Copy(origen, destino);

        (await almacen.LeerAsync(b, ReglasAdjunto.ClaveEcontrato(b, idB), ct)).Should().BeNull();
    }

    [Fact]
    public async Task NoPdf_OVacio_OGrande_SeRechaza()
    {
        var ct = TestContext.Current.CancellationToken;
        var almacen = Almacen();
        var t = Guid.NewGuid();

        var texto = await Assert.ThrowsAsync<AdjuntoInvalidoException>(() => almacen.GuardarEcontratoAsync(t, Guid.NewGuid(), Encoding.ASCII.GetBytes("hola"), ct));
        texto.Codigo.Should().Be("ADJUNTO_TIPO_INVALIDO");
        var vacio = await Assert.ThrowsAsync<AdjuntoInvalidoException>(() => almacen.GuardarEcontratoAsync(t, Guid.NewGuid(), [], ct));
        vacio.Codigo.Should().Be("ADJUNTO_TAMANO_INVALIDO");
        var grande = new byte[(5 * 1024 * 1024) + 1];
        Array.Copy(Pdf, grande, Pdf.Length);
        var g = await Assert.ThrowsAsync<AdjuntoInvalidoException>(() => almacen.GuardarEcontratoAsync(t, Guid.NewGuid(), grande, ct));
        g.Codigo.Should().Be("ADJUNTO_TAMANO_INVALIDO");

        var justo = new byte[5 * 1024 * 1024];
        Array.Copy(Pdf, justo, Pdf.Length);
        (await almacen.GuardarEcontratoAsync(t, Guid.NewGuid(), justo, ct)).Tamano.Should().Be(justo.Length);
    }

    [Fact]
    public void ConfiguracionDeDesarrollo_UsaDiscoLocal_NoElFileManager()
    {
        var cfg = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.Development.json"), optional: false)
            .Build();
        var services = new ServiceCollection();
        services.AddAlmacenAdjuntos(cfg, new Entorno("Development"));

        cfg[AdjuntosRegistro.ClaveProveedor].Should().Be("Disco");
        cfg["Iruc:Adjuntos:FileManager:BaseUrl"].Should().BeNull();
        services.BuildServiceProvider().GetRequiredService<IAlmacenAdjuntos>().GetType().Name.Should().Be("AlmacenDisco");
    }

    [Fact]
    public void FueraDeDevelopment_SinProveedor_NoArranca()
    {
        var act = () => Almacen(proveedor: null, env: "Production");
        act.Should().Throw<InvalidOperationException>().WithMessage("*Iruc__Adjuntos__Proveedor*");
    }

    [Fact]
    public void FileManager_SinUrlOSinLlave_NoArranca()
    {
        var sinUrl = () => Almacen("FileManager", "Production");
        sinUrl.Should().Throw<InvalidOperationException>().WithMessage("*BaseUrl*");

        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [AdjuntosRegistro.ClaveProveedor] = "FileManager",
            ["Iruc:Adjuntos:FileManager:BaseUrl"] = "http://fm.invalid/",
        }).Build();
        var sinLlave = () => new ServiceCollection().AddAlmacenAdjuntos(cfg, new Entorno("Production"));
        sinLlave.Should().Throw<InvalidOperationException>().WithMessage("*Iruc__Adjuntos__Llave*");
    }

    [Fact]
    public async Task FileManager_GuardaCifrado_YLeeDeVuelta_ConUnFake()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeFileManager();
        var llave = Convert.ToBase64String(new byte[32].Select((_, i) => (byte)(i + 1)).ToArray());
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [AdjuntosRegistro.ClaveProveedor] = "FileManager",
            ["Iruc:Adjuntos:FileManager:BaseUrl"] = "http://fm.invalid/",
            [AdjuntosRegistro.ClaveLlave] = llave,
        }).Build();
        var services = new ServiceCollection();
        services.AddAlmacenAdjuntos(cfg, new Entorno("Production"));
        services.AddHttpClient<IAlmacenAdjuntos, AlmacenFileManager>().ConfigurePrimaryHttpMessageHandler(() => fake);
        var almacen = services.BuildServiceProvider().GetRequiredService<IAlmacenAdjuntos>();
        var tenant = Guid.NewGuid();

        var guardado = await almacen.GuardarEcontratoAsync(tenant, Guid.NewGuid(), Pdf, ct);

        guardado.Referencia.Should().EndWith("@fm-1").And.StartWith($"iruc/{tenant:D}/econtratos/");
        fake.Subido.Should().NotBeNull();
        Encoding.ASCII.GetString(fake.Subido!).Should().NotContain("%PDF-");
        (await almacen.LeerAsync(tenant, guardado.Referencia, ct)).Should().Equal(Pdf);
        (await almacen.LeerAsync(Guid.NewGuid(), guardado.Referencia, ct)).Should().BeNull();
    }

    [Fact]
    public void Descarga_SoloSuperAdminYAdminDeLaCompania()
    {
        var tenant = Guid.NewGuid();
        var otro = Guid.NewGuid();
        var superAdmin = Usuario("SuperAdmin", null);
        var admin = Usuario("AdminCompany", tenant);
        var operador = Usuario("Operator", tenant);
        var servicio = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "svc-iruc"), new Claim("role", "SuperAdmin")], "t"));

        PoliticaDescargaEcontrato.Cumple(superAdmin).Should().BeTrue();
        PoliticaDescargaEcontrato.PuedeDescargar(superAdmin, otro).Should().BeTrue();
        PoliticaDescargaEcontrato.PuedeDescargar(admin, tenant).Should().BeTrue();
        PoliticaDescargaEcontrato.PuedeDescargar(admin, otro).Should().BeFalse("el Admin solo ve lo de su compañía");
        PoliticaDescargaEcontrato.Cumple(operador).Should().BeFalse();
        PoliticaDescargaEcontrato.Cumple(servicio).Should().BeFalse();
        PoliticaDescargaEcontrato.Cumple(new ClaimsPrincipal(new ClaimsIdentity())).Should().BeFalse();
    }

    private static ClaimsPrincipal Usuario(string rol, Guid? tenant)
    {
        var claims = new List<Claim> { new("sub", Guid.NewGuid().ToString()), new("role", rol) };
        if (tenant is { } t)
            claims.Add(new Claim("tenant_id", t.ToString()));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "t"));
    }

    private sealed class Entorno(string nombre) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = nombre;
        public string ApplicationName { get; set; } = "Flit.Iruc.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class FakeFileManager : HttpMessageHandler
    {
        public byte[]? Subido { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var ruta = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Post && ruta.EndsWith("/api/v1/files", StringComparison.Ordinal))
                return Json("""{"id":"fm-1","presignedUrl":{"url":"http://almacen.invalid/subida","method":"PUT"}}""");
            if (request.Method == HttpMethod.Put)
            {
                Subido = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
                return new HttpResponseMessage(HttpStatusCode.OK);
            }

            if (ruta.EndsWith("/fm-1/presigned-url", StringComparison.Ordinal))
                return Json("""{"presignedUrl":{"url":"http://almacen.invalid/bajada"}}""");
            if (request.Method == HttpMethod.Get && ruta == "/bajada")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Subido!) };
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json(string json) =>
            new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}
