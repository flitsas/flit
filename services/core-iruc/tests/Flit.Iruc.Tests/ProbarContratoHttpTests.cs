using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Flit.Iruc.Api;
using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>
/// HU #15197 por HTTP: permiso, 429 y 502. Sin core-consultas configurado la consulta externa falla cerrada, así que ningún
/// proveedor recibe llamadas.
/// </summary>
public sealed class ProbarContratoHttpTests : BaseEfimera
{
    private const string Ruta = "/api/v1/iruc/catalogo/servicios/probar-contrato";

    private sealed class Autenticacion(IOptionsMonitor<AuthenticationSchemeOptions> o, ILoggerFactory l, UrlEncoder u)
        : AuthenticationHandler<AuthenticationSchemeOptions>(o, l, u)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var claims = new List<Claim> { new("sub", "usuario-prueba") };
            if (Request.Headers["x-prueba-rol"] == "superadmin")
                claims.Add(new Claim("role", "SuperAdmin"));
            var identidad = new ClaimsIdentity(claims, Scheme.Name, "sub", "role");
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identidad), Scheme.Name)));
        }
    }

    private async Task<WebApplication> ArrancarAsync()
    {
        var app = Program.Build([], b =>
        {
            b.WebHost.UseTestServer();
            b.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Servicio"] = ConexionBase,
                ["Platform:ServiceClient:ClientSecret"] = "secreto-de-prueba",
                ["Iruc:Adjuntos:Proveedor"] = "Disco",
                ["Iruc:Adjuntos:Ruta"] = Path.Combine(Path.GetTempPath(), "flit-iruc-tests-adjuntos"),
                ["Platform:ServiceClient:TokenEndpoint"] = "http://core-identity/connect/token",
                ["Platform:Auth:JwksUri"] = "http://core-identity/.well-known/jwks.json",
                ["Platform:Auth:Issuers:0"] = "https://hub.prueba/",
                ["Platform:Messaging:ConnectionString"] = "amqp://flit:x@127.0.0.1:1/",
                ["Servicio:GrpcPort"] = "5998",
                [ProbarContratoHandler.ClaveTenant] = "99999999-9999-4999-8999-999999999999",
                [ProbarContratoHandler.ClaveDato] = "DATO-EJEMPLO-000",
            });
            b.Services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, Autenticacion>("prueba", null);
            b.Services.PostConfigure<AuthenticationOptions>(o => o.DefaultScheme = o.DefaultAuthenticateScheme = o.DefaultChallengeScheme = o.DefaultForbidScheme = "prueba");
        });
        await app.StartAsync();
        return app;
    }

    [Fact]
    public async Task Cliente_Recibe403_YElSuperAdmin_502Y429()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        Guid proveedorId;
        await using (var db = NuevoContexto())
            (_, proveedorId) = await Semilla.ServicioAsync(db);
        await using var app = await ArrancarAsync();
        var cliente = app.GetTestClient();
        var cuerpo = new
        {
            codigo = "NUEVO-HTTP", proveedorId, url = "https://api.proveedor.test/v1", metodo = "POST",
            parametros = new[] { new { nombre = "cedula", origen = "usuario", etiqueta = "Cédula", ubicacion = "cuerpo" } },
            mapeo = Array.Empty<object>(),
        };

        (await cliente.PostAsJsonAsync(Ruta, cuerpo, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        cliente.DefaultRequestHeaders.Add("x-prueba-rol", "superadmin");
        for (var i = 0; i < LimiteDePruebas.Maximo; i++)
        {
            var r = await cliente.PostAsJsonAsync(Ruta, cuerpo, ct);
            r.StatusCode.Should().Be(HttpStatusCode.BadGateway);
            (await r.Content.ReadAsStringAsync(ct)).Should().Contain("proveedor_no_responde").And.NotContain("DATO-EJEMPLO-000");
        }

        var excedida = await cliente.PostAsJsonAsync(Ruta, cuerpo, ct);
        excedida.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await excedida.Content.ReadAsStringAsync(ct)).Should().Contain("demasiadas_pruebas");
    }
}
