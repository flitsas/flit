using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using FluentAssertions;
using Xunit;

namespace Flit.Admin.Tests.Integrations;

/// <summary>HU #15205 — el 401 de la consulta externa de IRUC suma <c>codigo</c>; las demás rutas externas no cambian.</summary>
public sealed class ExternalIrucPaseVencidoTests(ExternalApiContractTests.Factory factory) : IClassFixture<ExternalApiContractTests.Factory>
{
    private const string RutaIruc = "/api/v1/external/iruc/consultas/SERVICIO-1";

    private async Task<(HttpResponseMessage Respuesta, JsonElement Cuerpo)> SinPaseValido(HttpMethod metodo, string ruta, string? pase)
    {
        var ct = TestContext.Current.CancellationToken;
        using var peticion = new HttpRequestMessage(metodo, ruta);
        if (pase is not null)
        {
            peticion.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pase);
        }

        var respuesta = await factory.CreateClient().SendAsync(peticion, ct);
        using var json = JsonDocument.Parse(await respuesta.Content.ReadAsStringAsync(ct));
        return (respuesta, json.RootElement.Clone());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("no-es-un-pase")]
    public async Task Iruc_sin_pase_valido_responde_401_con_pase_vencido_y_conserva_lo_demas(string? pase)
    {
        var (respuesta, cuerpo) = await SinPaseValido(HttpMethod.Post, RutaIruc, pase);

        respuesta.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        respuesta.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        respuesta.Headers.WwwAuthenticate.ToString().Should().Be("Bearer");
        cuerpo.GetProperty("codigo").GetString().Should().Be("pase_vencido");
        cuerpo.GetProperty("code").GetString().Should().Be("invalid_token");
        cuerpo.GetProperty("title").GetString().Should().Be("invalid_token");
        cuerpo.GetProperty("status").GetInt32().Should().Be(401);
        cuerpo.GetProperty("detail").GetString().Should().Be("Falta el token de acceso o no es válido para este recurso.");
        cuerpo.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("type", "title", "status", "detail", "code", "codigo");
    }

    [Theory]
    [InlineData("GET", "/api/v1/external/tramites/sync")]
    [InlineData("POST", "/api/v1/external/tramites/0192b7c4-5e6a-7d10-9f21-3a4b5c6d7e8f/adjuntos")]
    [InlineData("GET", "/api/v1/external/tramites/0192b7c4-5e6a-7d10-9f21-3a4b5c6d7e8f/adjuntos/0192b7c4-9a1b-7c2d-8e3f-4a5b6c7d8e9f/url")]
    public async Task Las_demas_rutas_externas_responden_igual_que_antes(string metodo, string ruta)
    {
        var (respuesta, cuerpo) = await SinPaseValido(new HttpMethod(metodo), ruta, pase: null);

        respuesta.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        cuerpo.GetRawText().Should().Be(
            """{"type":"about:blank","title":"invalid_token","status":401,"detail":"Falta el token de acceso o no es válido para este recurso.","code":"invalid_token"}""");
    }
}
