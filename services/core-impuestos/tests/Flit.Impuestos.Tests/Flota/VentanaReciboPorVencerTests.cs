using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Impuestos.Tests.Api;
using Flit.Impuestos.Tests.Configuracion;
using FluentAssertions;
using Xunit;

namespace Flit.Impuestos.Tests.Flota;

/// <summary>
/// HU #14959 (B12, D5) — ventana de «recibo por vencer» por compañía: 15 días por defecto, entre 1 y 90 (400 VENTANA_INVALIDA con
/// «La ventana debe estar entre 1 y 90 días»), expuesta en la configuración operativa y aislada por compañía.
/// </summary>
/// <example>
/// <code>
/// await cliente.PutAsJsonAsync(ConfiguracionTests.Ruta, new { maxRegistrosLote = (int?)null, correosAviso = Array.Empty&lt;string&gt;(), ventanaReciboPorVencerDias = 30 }, ct);
/// </code>
/// </example>
public sealed class VentanaReciboPorVencerTests(ApiConfiguracionFixture fixture) : IClassFixture<ApiConfiguracionFixture>
{
    public const string LiteralVentanaInvalida = "La ventana debe estar entre 1 y 90 días";

    private ApiDePrueba Api => fixture.Api;

    [Fact]
    public async Task Sin_configurar_la_ventana_es_15()
    {
        var ct = TestContext.Current.CancellationToken;
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);

        using var r = await Api.Cliente(ConfiguracionTests.TokenAdmin(Api, Guid.NewGuid())).GetAsync(ConfiguracionTests.Ruta, ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK);
        using var json = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        json.RootElement.GetProperty("operativa").GetProperty("ventanaReciboPorVencerDias").GetInt32().Should().Be(15);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(91)]
    public async Task Fuera_de_rango_es_400_VENTANA_INVALIDA(int dias)
    {
        var ct = TestContext.Current.CancellationToken;
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);

        using var r = await Api.Cliente(ConfiguracionTests.TokenAdmin(Api, Guid.NewGuid())).PutAsJsonAsync(ConfiguracionTests.Ruta,
            new { maxRegistrosLote = (int?)null, correosAviso = Array.Empty<string>(), ventanaReciboPorVencerDias = dias }, ct);

        r.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var texto = await r.Content.ReadAsStringAsync(ct);
        texto.Should().Contain("VENTANA_INVALIDA").And.Contain(LiteralVentanaInvalida);
    }

    [Fact]
    public async Task Guardar_30_en_una_compania_no_cambia_la_otra_y_ausente_conserva_el_valor()
    {
        var ct = TestContext.Current.CancellationToken;
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var a = Api.Cliente(ConfiguracionTests.TokenAdmin(Api, Guid.NewGuid()));
        var b = Api.Cliente(ConfiguracionTests.TokenAdmin(Api, Guid.NewGuid()));

        using var guardada = await a.PutAsJsonAsync(ConfiguracionTests.Ruta,
            new { maxRegistrosLote = (int?)null, correosAviso = Array.Empty<string>(), ventanaReciboPorVencerDias = 30 }, ct);
        guardada.StatusCode.Should().Be(HttpStatusCode.OK, await guardada.Content.ReadAsStringAsync(ct));
        using var sinVentana = await a.PutAsJsonAsync(ConfiguracionTests.Ruta,
            new { maxRegistrosLote = (int?)null, correosAviso = Array.Empty<string>() }, ct);
        sinVentana.StatusCode.Should().Be(HttpStatusCode.OK);

        (await VentanaAsync(a, ct)).Should().Be(30, "ausente conserva el valor");
        (await VentanaAsync(b, ct)).Should().Be(15, "la compañía B no cambia");
    }

    private static async Task<int> VentanaAsync(HttpClient cliente, CancellationToken ct)
    {
        using var r = await cliente.GetAsync(ConfiguracionTests.Ruta, ct);
        using var json = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        return json.RootElement.GetProperty("operativa").GetProperty("ventanaReciboPorVencerDias").GetInt32();
    }
}
