using System.Net;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Yarp.ReverseProxy;

namespace Flit.Gateway.Tests;

/// <summary>
/// HU #15305 y #15310 — cotizar y simular pueden tardar hasta 50 s, así que sus dos POST van a core-api por un cluster
/// propio de 60 s. Todo lo demás, incluido el GET de la misma ruta, sigue por el cluster general, que corta a los 30 s.
/// </summary>
public sealed class CotizacionRoutingTests : IAsyncLifetime
{
    private const string Cluster = "core-api-cotizacion-cluster";
    private const string RutaCotizar = "/api/v1/tramites/instances/00000000-0000-0000-0000-000000000001/quote";
    private const string RutaSimular = "/api/v1/admin/plataforma/quote-simulations";

    private WebApplication? _general;
    private WebApplication? _cotizacion;

    public async ValueTask InitializeAsync()
    {
        _general = await StartBackendAsync("general");
        _cotizacion = await StartBackendAsync("cotizacion");
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var backend in new[] { _general, _cotizacion })
        {
            if (backend is not null)
            {
                await backend.DisposeAsync();
            }
        }
    }

    [Theory]
    [InlineData("POST", RutaCotizar, "cotizacion")]
    [InlineData("POST", RutaSimular, "cotizacion")]
    [InlineData("GET", RutaCotizar, "general")]
    [InlineData("GET", RutaSimular, "general")]
    [InlineData("GET", RutaCotizar + "/reconciliations", "general")]
    [InlineData("POST", RutaCotizar + "/reconciliations", "general")]
    [InlineData("POST", RutaSimular + "/otra", "general")]
    [InlineData("POST", "/api/v1/tramites/instances/00000000-0000-0000-0000-000000000001/submit", "general")]
    [InlineData("GET", "/api/v1/tramites/instances/00000000-0000-0000-0000-000000000001", "general")]
    public async Task CadaPeticion_LlegaASuCluster_ConLaRutaIntacta(string metodo, string ruta, string destino)
    {
        using var gateway = Gateway();
        using var request = new HttpRequestMessage(new HttpMethod(metodo), ruta + "?x=1");
        var response = await gateway.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))
            .Should().Be($"{destino} {metodo} {ruta}?x=1");
    }

    [Theory]
    [InlineData("tramites-cotizar-route", "/api/v1/tramites/instances/{id}/quote")]
    [InlineData("plataforma-simular-cotizacion-route", RutaSimular)]
    public void LasDosRutas_SonSoloPost_ConLaPoliticaGeneralYAntesQueElla(string routeId, string plantilla)
    {
        using var gateway = Gateway();
        var routes = gateway.Services.GetRequiredService<IProxyStateLookup>().GetRoutes().ToList();
        var general = routes.Single(r => r.Config.RouteId == "core-api-route").Config;
        var ruta = routes.SingleOrDefault(r => r.Config.RouteId == routeId)?.Config;

        ruta.Should().NotBeNull($"el gateway debe declarar {routeId}");
        ruta!.ClusterId.Should().Be(Cluster);
        ruta.Match.Path.Should().Be(plantilla);
        ruta.Match.Methods.Should().Equal("POST");
        ruta.AuthorizationPolicy.Should().Be("JwtRequired").And.Be(general.AuthorizationPolicy);
        (ruta.Order ?? 0).Should().BeLessThan(general.Order ?? 0);
    }

    [Fact]
    public void SoloEsasDosRutas_UsanElClusterDe60Segundos()
    {
        using var gateway = Gateway();
        var lookup = gateway.Services.GetRequiredService<IProxyStateLookup>();

        lookup.TryGetCluster(Cluster, out var cotizacion).Should().BeTrue($"el gateway debe declarar {Cluster}");
        lookup.TryGetCluster("core-api-cluster", out var general).Should().BeTrue();
        cotizacion!.Model.Config.HttpRequest?.ActivityTimeout.Should().Be(TimeSpan.FromSeconds(60));
        general!.Model.Config.HttpRequest?.ActivityTimeout.Should().Be(TimeSpan.FromSeconds(30));
        lookup.GetRoutes().Where(r => r.Config.ClusterId == Cluster).Select(r => r.Config.RouteId)
            .Should().BeEquivalentTo("tramites-cotizar-route", "plataforma-simular-cotizacion-route");
    }

    /// <summary>Sin esta variable, en QA y PDN el cluster nuevo apuntaría al puerto de DEV (502).</summary>
    [Fact]
    public void ElCompose_DaAlClusterNuevoLaMismaDireccionQueAlGeneral()
    {
        var compose = File.ReadAllText(Path.Combine(RepoRoot(), "docker-compose.prod.yml"));

        var general = DireccionEnCompose(compose, "core-api-cluster");
        general.Should().NotBeNull();
        DireccionEnCompose(compose, Cluster).Should().Be(general);
    }

    private static string? DireccionEnCompose(string compose, string cluster)
    {
        var match = Regex.Match(
            compose,
            $@"^\s+ReverseProxy__Clusters__{Regex.Escape(cluster)}__Destinations__core-api-1__Address:\s*(\S+)\s*$",
            RegexOptions.Multiline);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "docker-compose.prod.yml")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("No se encontró docker-compose.prod.yml.");
    }

    private WebApplicationFactory<Program> Gateway() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("Gateway:DisableJwtPolicy", "false");
            b.UseSetting("ReverseProxy:Clusters:core-api-cluster:Destinations:core-api-1:Address", Address(_general!));
            b.UseSetting($"ReverseProxy:Clusters:{Cluster}:Destinations:core-api-1:Address", Address(_cotizacion!));
        });

    private static async Task<WebApplication> StartBackendAsync(string name)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        app.Run(context => context.Response.WriteAsync(
            $"{name} {context.Request.Method} {context.Request.Path}{context.Request.QueryString}"));
        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }

    private static string Address(WebApplication app) =>
        app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First() + "/";
}
