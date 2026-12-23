using Flit.Api.Identity;
using Flit.Identity.Api;
using Flit.Modules.Platform.Application.Hosts;
using Flit.Modules.Security.Application.Products;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenIddict.Abstractions;
using Xunit;

namespace Flit.Identity.Tests;

/// <summary>
/// Varias instancias de core-identity (réplicas, o los hosts de prueba que el CI arranca en paralelo contra la misma base)
/// sincronizan los clientes OIDC a la vez. Si una crea el cliente entre el Find y el Create de otra, OpenIddict rechaza
/// el segundo Create con <see cref="OpenIddictExceptions.ValidationException"/> («An application with the same client
/// identifier already exists»). Antes eso tumbaba el arranque del host (CI de los PR #596/#597); ahora el intento
/// siguiente encuentra el cliente y lo actualiza.
/// <para>
/// Uso de ejemplo: <c>await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => sync.StartAsync(ct)))</c> sin el cliente en la
/// base → ninguna llamada falla y el cliente queda creado una sola vez.
/// </para>
/// </summary>
public sealed class OidcClientSyncConcurrenciaTests : IClassFixture<OidcClientSyncConcurrenciaTests.Host>
{
    private const int Instancias = 8;
    private const int Rondas = 5;

    private readonly Host _host;

    public OidcClientSyncConcurrenciaTests(Host host) => _host = host;

    [Fact]
    public async Task SincronizacionesSimultaneas_DelMismoCliente_NoFallanYLoDejanCreado()
    {
        var ct = TestContext.Current.CancellationToken;
        var sync = _host.Services.GetServices<IHostedService>().OfType<OidcClientSync>().Single();
        var clientId = OidcClientSync.ProductClient(
            ProductCodes.All[0],
            _host.Services.GetRequiredService<IProductHosts>(),
            _host.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<OidcOptions>>().Value).ClientId!;

        for (var ronda = 0; ronda < Rondas; ronda++)
        {
            await BorrarClienteAsync(clientId, ct);

            var sincronizar = () => Task.WhenAll(Enumerable.Range(0, Instancias).Select(_ => Task.Run(() => sync.StartAsync(ct), ct)));

            await sincronizar.Should().NotThrowAsync($"ronda {ronda + 1}: la carrera entre instancias no debe tumbar el arranque");
            (await ExisteAsync(clientId, ct)).Should().BeTrue();
        }
    }

    /// <summary>
    /// HU #14694 (plan §8): con <c>ProductCodes.Impuestos</c> en el catálogo, el arranque registra el cliente OIDC del
    /// producto (<c>client_id</c> = <c>impuestos</c>) con su retorno <c>/auth/callback</c>.
    /// </summary>
    [Fact]
    public async Task Sincronizacion_RegistraElClienteDelProductoImpuestos()
    {
        var ct = TestContext.Current.CancellationToken;
        var sync = _host.Services.GetServices<IHostedService>().OfType<OidcClientSync>().Single();

        await sync.StartAsync(ct);

        await using var scope = _host.Services.CreateAsyncScope();
        var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var app = await manager.FindByClientIdAsync("impuestos", ct);
        app.Should().NotBeNull("el cliente del producto Impuestos queda registrado al sincronizar");
        var retornos = await manager.GetRedirectUrisAsync(app!, ct);
        retornos.Should().ContainSingle(u => new Uri(u).AbsolutePath == "/auth/callback");
    }

    private async Task BorrarClienteAsync(string clientId, CancellationToken ct)
    {
        // El CI comparte la base entre hosts. Otra instancia puede mover la fila entre el Find y el
        // Delete: OpenIddict espera 1 fila y, si afecta 0, lanza ConcurrencyException. El arranque
        // real ya reintenta esa carrera; esta limpieza no debe tumbar la prueba.
        const int intentos = 5;
        for (var intento = 1; intento <= intentos; intento++)
        {
            try
            {
                await using var scope = _host.Services.CreateAsyncScope();
                var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
                if (await manager.FindByClientIdAsync(clientId, ct) is not { } app)
                    return;
                await manager.DeleteAsync(app, ct);
                return;
            }
            catch (OpenIddictExceptions.ConcurrencyException)
            {
            }
        }
    }

    private async Task<bool> ExisteAsync(string clientId, CancellationToken ct)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        return await manager.FindByClientIdAsync(clientId, ct) is not null;
    }

    /// <summary>core-identity con OIDC encendido (necesario para que exista <see cref="OidcClientSync"/>).</summary>
    public sealed class Host : WebApplicationFactory<IdentityApiEntryPoint>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("Suite:Oidc:Enabled", "true");
            builder.UseSetting("Suite:Hosts:Environment", "dev");
        }
    }
}
