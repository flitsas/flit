using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Flit.Iruc.Api;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>
/// HU #15180: habilitar con econtrato opcional, agregarlo después y descargarlo, por HTTP contra el anfitrión real (Postgres
/// efímero y almacén en disco en una carpeta temporal). Solo se reemplaza la autenticación por una que lee los datos de la
/// cabecera <c>X-Prueba</c> (<c>sub|rol|compañía</c>); las políticas de autorización son las de producción.
/// </summary>
public sealed class EcontratoHabilitacionEndpointsTests : BaseEfimera, IAsyncLifetime
{
    private const string Base = "/api/v1/iruc/habilitaciones";
    private const string SuperAdmin = "admin-1|SuperAdmin|";
    private static readonly string AdminDeA = $"u-a|AdminCompany|{Semilla.ClienteA}";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"flit-iruc-econtrato-{Guid.NewGuid():N}");
    private readonly List<WebApplication> _apps = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public new async ValueTask DisposeAsync()
    {
        foreach (var app in _apps)
            await app.DisposeAsync();
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
        await base.DisposeAsync();
    }

    private async Task<HttpClient> ClienteAsync()
    {
        await using (var db = NuevoContexto())
            await Semilla.ServicioAsync(db);
        var app = Program.Build([], b =>
        {
            b.WebHost.UseTestServer();
            b.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Servicio"] = ConexionBase,
                ["Platform:ServiceClient:ClientSecret"] = "secreto-de-prueba",
                ["Platform:ServiceClient:TokenEndpoint"] = "http://core-identity/connect/token",
                ["Platform:Auth:JwksUri"] = "http://core-identity/.well-known/jwks.json",
                ["Platform:Auth:Issuers:0"] = "https://hub.prueba/",
                ["Platform:Messaging:ConnectionString"] = "amqp://flit:x@127.0.0.1:1/",
                ["Iruc:Adjuntos:Proveedor"] = "Disco",
                ["Iruc:Adjuntos:Ruta"] = _dir,
                [ServicioSettings.GrpcPortKey] = "5996",
                [Flit.Iruc.Api.Habilitaciones.DespachadorAvisosServicio.ClaveIntervalo] = "0",
            });
            b.Services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, AutenticacionDePrueba>(AutenticacionDePrueba.Esquema, null);
            b.Services.PostConfigure<AuthenticationOptions>(o =>
            {
                o.DefaultAuthenticateScheme = AutenticacionDePrueba.Esquema;
                o.DefaultChallengeScheme = AutenticacionDePrueba.Esquema;
                o.DefaultForbidScheme = AutenticacionDePrueba.Esquema;
            });
        });
        _apps.Add(app);
        await app.StartAsync(Ct);
        return app.GetTestClient();
    }

    private static byte[] Pdf(int bytes = 64)
    {
        var b = new byte[bytes];
        Encoding.ASCII.GetBytes("%PDF-1.7\n").CopyTo(b, 0);
        b[^1] = 7;
        return b;
    }

    private static MultipartFormDataContent Formulario(byte[]? archivo, string nombre = "contrato.pdf", bool conDatos = true, string campo = "econtrato")
    {
        var f = new MultipartFormDataContent();
        if (conDatos)
        {
            foreach (var (k, v) in new[]
            {
                ("tenantId", Semilla.ClienteA.ToString()), ("nombreCliente", "Cliente Uno SAS"), ("servicio", Semilla.Servicio),
                ("precio", "900.50"), ("cupo", "100"), ("inicio", "2026-12-01"), ("fin", "2099-12-01"),
            })
                f.Add(new StringContent(v), k);
        }

        if (archivo is not null)
        {
            var c = new ByteArrayContent(archivo);
            c.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            f.Add(c, campo, nombre);
        }

        return f;
    }

    private static object Json() => new
    {
        tenantId = Semilla.ClienteA, nombreCliente = "Cliente Uno SAS", servicio = Semilla.Servicio, precio = 900m, cupo = 100L,
        inicio = "2026-12-01", fin = "2099-12-01",
    };

    private static async Task<HttpResponseMessage> EnviarAsync(HttpClient c, HttpMethod metodo, string url, string? quien, HttpContent? cuerpo = null)
    {
        using var req = new HttpRequestMessage(metodo, url) { Content = cuerpo };
        if (quien is not null)
            req.Headers.Add("X-Prueba", quien);
        return await c.SendAsync(req, Ct);
    }

    private static async Task<JsonElement> CuerpoAsync(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private async Task<int> HabilitacionesAsync()
    {
        await using var db = NuevoContexto();
        return await db.Habilitaciones.CountAsync(Ct);
    }

    private int Archivos() => Directory.Exists(_dir) ? Directory.GetFiles(_dir, "*.enc", SearchOption.AllDirectories).Length : 0;

    private static async Task<Guid> CrearSinEcontratoAsync(HttpClient c)
    {
        var r = await EnviarAsync(c, HttpMethod.Post, Base, SuperAdmin, JsonContent.Create(Json()));
        r.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await CuerpoAsync(r)).GetProperty("id").GetGuid();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SinArchivo_SeCrea_YLaRespuestaLoIndica(bool multipart)
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var c = await ClienteAsync();

        var r = await EnviarAsync(c, HttpMethod.Post, Base, SuperAdmin, multipart ? Formulario(null) : JsonContent.Create(Json()));

        r.StatusCode.Should().Be(HttpStatusCode.Created);
        var v = await CuerpoAsync(r);
        v.GetProperty("tieneEcontrato").GetBoolean().Should().BeFalse();
        v.GetProperty("econtratoNombre").ValueKind.Should().Be(JsonValueKind.Null);
        v.GetProperty("mensaje").GetString().Should().Be("Habilitación guardada sin econtrato.");
        Archivos().Should().Be(0);
    }

    [Fact]
    public async Task ConPdfDe2Mb_SeCrea_ConElNombreSaneado_YSeDescargaIgual()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var c = await ClienteAsync();
        var pdf = Pdf(2 * 1024 * 1024);

        var r = await EnviarAsync(c, HttpMethod.Post, Base, SuperAdmin, Formulario(pdf, "..\\..\\Contrato Uno.pdf"));

        r.StatusCode.Should().Be(HttpStatusCode.Created);
        var v = await CuerpoAsync(r);
        v.GetProperty("tieneEcontrato").GetBoolean().Should().BeTrue();
        v.GetProperty("econtratoNombre").GetString().Should().Be("Contrato Uno.pdf");
        v.GetProperty("econtratoTamano").GetInt64().Should().Be(pdf.Length);
        v.GetProperty("precio").GetDecimal().Should().Be(900.50m);
        v.GetProperty("mensaje").GetString().Should().Be("Habilitación guardada. Econtrato: Contrato Uno.pdf");

        var d = await EnviarAsync(c, HttpMethod.Get, $"{Base}/{v.GetProperty("id").GetGuid()}/econtrato", SuperAdmin);
        d.StatusCode.Should().Be(HttpStatusCode.OK);
        d.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        d.Content.Headers.ContentDisposition!.DispositionType.Should().Be("attachment");
        d.Content.Headers.ContentDisposition.FileNameStar.Should().Be("Contrato Uno.pdf");
        d.Headers.CacheControl!.NoStore.Should().BeTrue();
        (await d.Content.ReadAsByteArrayAsync(Ct)).Should().Equal(pdf);
    }

    [Theory]
    [InlineData("grande")]
    [InlineData("falso")]
    [InlineData("extension")]
    [InlineData("vacio")]
    [InlineData("otroCampo")]
    public async Task ArchivoInvalido_Responde400_YNoCreaNada(string caso)
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var c = await ClienteAsync();
        var cuerpo = caso switch
        {
            "grande" => Formulario(Pdf(6 * 1024 * 1024)),
            "falso" => Formulario(Encoding.ASCII.GetBytes("MZ esto no es un PDF")),
            "extension" => Formulario(Pdf(), "contrato.exe"),
            "vacio" => Formulario([]),
            _ => Formulario(Pdf(), campo: "archivo"),
        };

        var r = await EnviarAsync(c, HttpMethod.Post, Base, SuperAdmin, cuerpo);

        r.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CuerpoAsync(r)).GetProperty("errors").TryGetProperty("econtrato", out _).Should().BeTrue();
        (await HabilitacionesAsync()).Should().Be(0);
        Archivos().Should().Be(0);
    }

    [Fact]
    public async Task TipoDeContenidoNoAdmitido_Responde415()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var c = await ClienteAsync();

        var r = await EnviarAsync(c, HttpMethod.Post, Base, SuperAdmin, new StringContent("x", Encoding.UTF8, "text/plain"));

        r.StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);
        (await HabilitacionesAsync()).Should().Be(0);
    }

    [Fact]
    public async Task AgregarDespues_QuedaAsociado_SeDescarga_YSePuedeReemplazar()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var c = await ClienteAsync();
        var id = await CrearSinEcontratoAsync(c);
        var url = $"{Base}/{id}/econtrato";
        (await EnviarAsync(c, HttpMethod.Get, url, SuperAdmin)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var r = await EnviarAsync(c, HttpMethod.Post, url, SuperAdmin, Formulario(Pdf(), conDatos: false));
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        var v = await CuerpoAsync(r);
        v.GetProperty("mensaje").GetString().Should().Be("Econtrato cargado.");
        v.GetProperty("econtratoNombre").GetString().Should().Be("contrato.pdf");
        await using (var db = NuevoContexto())
            (await db.Habilitaciones.SingleAsync(h => h.Id == id, Ct)).ActualizadoPor.Should().Be("admin-1");

        var nuevo = Pdf(128);
        (await EnviarAsync(c, HttpMethod.Post, url, SuperAdmin, Formulario(nuevo, "otrosi.PDF", conDatos: false))).StatusCode.Should().Be(HttpStatusCode.OK);
        // Un intento inválido no toca el econtrato vigente.
        (await EnviarAsync(c, HttpMethod.Post, url, SuperAdmin, Formulario([1, 2, 3], conDatos: false))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await EnviarAsync(c, HttpMethod.Post, url, SuperAdmin, Formulario(null))).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var d = await EnviarAsync(c, HttpMethod.Get, url, SuperAdmin);
        (await d.Content.ReadAsByteArrayAsync(Ct)).Should().Equal(nuevo);
        d.Content.Headers.ContentDisposition!.FileNameStar.Should().Be("otrosi.PDF");

        var lista = await CuerpoAsync(await EnviarAsync(c, HttpMethod.Get, "/api/v1/iruc/servicios", AdminDeA));
        lista[0].GetProperty("tieneEcontrato").GetBoolean().Should().BeTrue();

        (await EnviarAsync(c, HttpMethod.Post, $"{Base}/{Guid.NewGuid()}/econtrato", SuperAdmin, Formulario(Pdf(), conDatos: false)))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Permisos_SoloSuperAdminCarga_YSoloElOElAdminDeLaCompaniaDescargan()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var c = await ClienteAsync();
        var id = await CrearSinEcontratoAsync(c);
        var url = $"{Base}/{id}/econtrato";
        (await EnviarAsync(c, HttpMethod.Post, url, SuperAdmin, Formulario(Pdf(), conDatos: false))).StatusCode.Should().Be(HttpStatusCode.OK);

        foreach (var quien in new[] { AdminDeA, $"u-a2|Operador|{Semilla.ClienteA}", $"svc-tramites|SuperAdmin|{Semilla.ClienteA}" })
        {
            (await EnviarAsync(c, HttpMethod.Post, url, quien, Formulario(Pdf(), conDatos: false))).StatusCode.Should().Be(HttpStatusCode.Forbidden, quien);
            (await EnviarAsync(c, HttpMethod.Post, Base, quien, Formulario(Pdf()))).StatusCode.Should().Be(HttpStatusCode.Forbidden, quien);
        }

        (await EnviarAsync(c, HttpMethod.Get, url, AdminDeA)).StatusCode.Should().Be(HttpStatusCode.OK);
        foreach (var quien in new[]
        {
            $"u-b|AdminCompany|{Semilla.ClienteB}", $"u-a2|Operador|{Semilla.ClienteA}", $"svc-tramites|SuperAdmin|{Semilla.ClienteA}",
        })
            (await EnviarAsync(c, HttpMethod.Get, url, quien)).StatusCode.Should().Be(HttpStatusCode.Forbidden, quien);

        (await EnviarAsync(c, HttpMethod.Get, url, null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await EnviarAsync(c, HttpMethod.Post, url, null, Formulario(Pdf(), conDatos: false))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task SiElAlmacenNoResponde_503_YNoSeCreaLaHabilitacion()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var c = await ClienteAsync();
        // La raíz del disco es un archivo: el almacén no puede crear sus carpetas.
        Directory.CreateDirectory(_dir);
        await File.WriteAllTextAsync(Path.Combine(_dir, "iruc"), "ocupado", Ct);

        var r = await EnviarAsync(c, HttpMethod.Post, Base, SuperAdmin, Formulario(Pdf()));

        r.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await HabilitacionesAsync()).Should().Be(0);
    }

    private sealed class AutenticacionDePrueba(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string Esquema = "prueba";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (Request.Headers["X-Prueba"].ToString().Split('|') is not [var sub, var rol, var tenant])
                return Task.FromResult(AuthenticateResult.NoResult());
            var claims = new List<Claim> { new("sub", sub), new("role", rol) };
            if (tenant.Length > 0)
                claims.Add(new Claim("tenant_id", tenant));
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Esquema));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Esquema)));
        }
    }
}
