using System.Security.Claims;
using System.Text.Encodings.Web;
using Flit.Iruc.Api;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Api.Authorization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Flit.Iruc.Tests.Apoyo;

/// <summary>
/// El servicio completo en memoria para probar las rutas de recargas. La autenticación se reemplaza por una de prueba (las
/// políticas son las reales), el contador de cupos por el de memoria y los despachadores quedan apagados: no sale ningún correo.
/// </summary>
internal sealed class AnfitrionDeRecargas : IAsyncDisposable
{
    private const string Esquema = "Prueba";
    private const string CabeceraRol = "X-Rol-Prueba";
    private readonly WebApplication _app;

    private AnfitrionDeRecargas(WebApplication app) => _app = app;

    public static async Task<AnfitrionDeRecargas> IniciarAsync(string conexion, CancellationToken ct)
    {
        var app = Program.Build([], b =>
        {
            b.WebHost.UseTestServer();
            b.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Servicio"] = conexion,
                ["Platform:ServiceClient:ClientSecret"] = "secreto-de-prueba",
                ["Iruc:Adjuntos:Proveedor"] = "Disco",
                ["Iruc:Adjuntos:Ruta"] = Path.Combine(Path.GetTempPath(), "flit-iruc-tests-adjuntos"),
                ["Platform:ServiceClient:TokenEndpoint"] = "http://core-identity/connect/token",
                ["Platform:Auth:JwksUri"] = "http://core-identity/.well-known/jwks.json",
                ["Platform:Auth:Issuers:0"] = "https://hub.prueba/",
                ["Platform:Messaging:ConnectionString"] = "amqp://flit:x@127.0.0.1:1/",
                [ServicioSettings.GrpcPortKey] = "5996",
                [DespachadorAvisosServicio.ClaveIntervalo] = "0",
            });
            b.Services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, AutenticacionDePrueba>(Esquema, null);
            b.Services.PostConfigure<AuthenticationOptions>(o =>
            {
                o.DefaultScheme = Esquema;
                o.DefaultAuthenticateScheme = Esquema;
                o.DefaultChallengeScheme = Esquema;
                o.DefaultForbidScheme = Esquema;
            });
            b.Services.AddSingleton<IContadorCupos>(new ContadorEnMemoria());
        });
        await app.StartAsync(ct);
        return new AnfitrionDeRecargas(app);
    }

    public HttpClient Cliente(bool superAdmin)
    {
        var cliente = _app.GetTestClient();
        cliente.DefaultRequestHeaders.Add(CabeceraRol, superAdmin ? AdminAuthorization.SuperAdminRole : "AdminCompany");
        return cliente;
    }

    public HttpClient Anonimo() => _app.GetTestClient();

    public async Task DespacharAsync(CancellationToken ct)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AvisosRecargaHandler>().DespacharPendientesAsync(10, ct);
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    private sealed class AutenticacionDePrueba(IOptionsMonitor<AuthenticationSchemeOptions> opciones, ILoggerFactory logs, UrlEncoder codificador)
        : AuthenticationHandler<AuthenticationSchemeOptions>(opciones, logs, codificador)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var rol = Request.Headers[CabeceraRol].ToString();
            if (rol.Length == 0)
                return Task.FromResult(AuthenticateResult.NoResult());
            var usuario = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "usuario-prueba"), new Claim("role_code", rol)], Esquema));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(usuario, Esquema)));
        }
    }
}
