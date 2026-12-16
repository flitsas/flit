using Flit.Consultas.Api;
using Flit.Consultas.Api.ConsultaExterna;
using Flit.Consultas.Api.Cupos;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Consultas.Tests;

/// <summary>
/// Épica #14780 — el cupo y la consulta al proveedor nacen encendidos. Sin eso, una compañía habilitada
/// recibe 503 al consultar. Un <c>false</c> explícito los apaga. Falta la llave no tumba el proceso.
/// </summary>
public sealed class IrucEncendidoTests
{
    [Fact]
    public void SinConfiguracion_ElCupoYLaConsultaAlProveedorNacenEncendidos()
    {
        var vacio = new ConfigurationBuilder().Build();

        Program.CuposDeIrucHabilitados(vacio).Should().BeTrue();
        Program.ConsultaExternaDeIrucHabilitada(vacio).Should().BeTrue();
        Program.HayLlaveDeCredencialExterna(vacio).Should().BeFalse();
    }

    [Fact]
    public void ConFalseExplicito_SeApagan()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [ContadorCupos.ClaveHabilitado] = "false",
            [ConsultaExternaFlags.ClaveHabilitado] = "false",
        }).Build();

        Program.CuposDeIrucHabilitados(config).Should().BeFalse();
        Program.ConsultaExternaDeIrucHabilitada(config).Should().BeFalse();
    }

    [Fact]
    public void ElProcesoArrancaSinLaLlave_YElCifradorFallaCerrado()
    {
        using var app = Program.Build([], Base);

        Program.CuposDeIrucHabilitados(app.Configuration).Should().BeTrue();
        Program.ConsultaExternaDeIrucHabilitada(app.Configuration).Should().BeTrue();

        using var alcance = app.Services.CreateScope();
        var resolver = () => alcance.ServiceProvider.GetRequiredService<ICifradorCredencialesExternas>();
        resolver.Should().Throw<InvalidOperationException>().WithMessage("*Consultas__Credenciales__Llaves__1*");
    }

    [Fact]
    public void ConLaLlave_ElCifradorQuedaDisponible()
    {
        using var app = Program.Build([], b =>
        {
            Base(b);
            b.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{CifradorCredencialesExternas.SeccionLlaves}:1"] = Convert.ToBase64String(new byte[32]),
            });
        });

        using var alcance = app.Services.CreateScope();
        alcance.ServiceProvider.GetRequiredService<ICifradorCredencialesExternas>().Should().NotBeNull();
    }

    private static void Base(WebApplicationBuilder b)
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
        });
    }
}
