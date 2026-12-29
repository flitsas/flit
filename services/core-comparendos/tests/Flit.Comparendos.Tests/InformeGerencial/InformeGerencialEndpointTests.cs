using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Tests.Api;
using Flit.Comparendos.Tests.Reportes;
using FluentAssertions;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.InformeGerencial;

/// <summary>
/// HU #14984 — borde de <c>GET /reportes/informe-gerencial.pdf</c> sobre la API de verdad con Postgres: permiso, módulo de reportes,
/// otra empresa, SuperAdmin sin empresa y rango; y la descarga de verdad con los métodos de S1 sobre datos reales.
/// </summary>
public sealed class InformeGerencialEndpointTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private const string Url = "/api/v1/comparendos/reportes/informe-gerencial.pdf";

    [Fact]
    public async Task SinPermiso_SinModulo_U_OtraEmpresa_403_SinArchivo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var conModulo = await EmpresaAsync(api, reportes: true);
        var sinModulo = await EmpresaAsync(api, reportes: false);

        var sinPermiso = await api.Cliente(new UsuarioDePrueba(conModulo, [Permisos.BandejaVer])).GetAsync(Url, ct);
        var noTieneModulo = await api.Cliente(new UsuarioDePrueba(sinModulo, [Permisos.ReportesVer])).GetAsync(Url, ct);
        var otra = await api.Cliente(new UsuarioDePrueba(conModulo, [Permisos.ReportesVer])).GetAsync($"{Url}?empresa={sinModulo}", ct);

        foreach (var r in new[] { sinPermiso, noTieneModulo, otra })
        {
            r.StatusCode.Should().Be(HttpStatusCode.Forbidden, await r.Content.ReadAsStringAsync(ct));
            r.Content.Headers.ContentType?.MediaType.Should().NotBe("application/pdf");
        }
    }

    [Fact]
    public async Task SuperAdminSinEmpresa_400_EmpresaRequerida_YRangoInvalido_422()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = await EmpresaAsync(api, reportes: true);

        var super = await api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true)).GetAsync(Url, ct);
        var alReves = await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.ReportesVer])).GetAsync($"{Url}?desde=2026-11-30&hasta=2026-11-01", ct);
        var largo = await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.ReportesVer])).GetAsync($"{Url}?desde=2020-01-01&hasta=2026-11-30", ct);

        super.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await super.Content.ReadAsStringAsync(ct)).Should().Contain("EMPRESA_REQUERIDA");
        // Como el resto de Reportes (AlcanceAsync): el rango inválido es una regla, 422.
        foreach (var r in new[] { alReves, largo })
        {
            r.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            (await r.Content.ReadAsStringAsync(ct)).Should().Contain("RANGO_INVALIDO");
        }
    }

    [Fact]
    public async Task NitDeOtraEmpresa_400_NitInvalido()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = await EmpresaAsync(api, reportes: true);

        var r = await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.ReportesVer])).GetAsync($"{Url}?nit={Guid.NewGuid()}", ct);

        r.StatusCode.Should().Be(HttpStatusCode.BadRequest, await r.Content.ReadAsStringAsync(ct));
        (await r.Content.ReadAsStringAsync(ct)).Should().Contain("NIT_INVALIDO");
    }

    [Fact]
    public async Task ConDatosReales_200_ElPdfDeLaEmpresa_ConNombreSeguroYSinCache()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        var (empresa, cliente, da) = await EscenarioGerente.EmpresaConDpAsync(api, ct);
        var ids = await IngresarAsync(api, empresa, Item("91000001", placa: "GZL987", valor: 1_200_000m), Item("91000002", placa: "GZL987"), Item("91000003", placa: "LLX518", fotomulta: false));
        await EscenarioGerente.DpAsync(api, cliente, ids.Single(x => x.Key.EndsWith("91000001", StringComparison.Ordinal)).Value, da, "Favorable", "2026-10-09", ct);
        const string alcance = "desde=2026-09-01&hasta=2026-10-09";

        var r = await cliente.GetAsync($"{Url}?{alcance}", ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(ct));
        r.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        r.Content.Headers.ContentDisposition!.FileNameStar.Should().Be("informe-gerencial-gestora-de-prueba-2026-09-01-2026-10-09.pdf");
        r.Headers.CacheControl!.NoStore.Should().BeTrue();
        var pdf = await r.Content.ReadAsByteArrayAsync(ct);
        pdf.Take(4).Should().Equal(0x25, 0x50, 0x44, 0x46);
        if (InformeGerencialPdfTests.Pdftotext(pdf) is not { } crudo)
            return; // Solo local: en CI basta el 200 y el %PDF.

        // Cifra = pantalla: lo que dicen los endpoints de la pantalla con el mismo alcance aparece tal cual en el PDF.
        var texto = Regex.Replace(crudo, @"\s+", " ");
        var cartera = await cliente.GetFromJsonAsync<JsonElement>($"{EscenarioGerente.Base}/reportes/gerente/cartera?{alcance}", ct);
        var hallazgos = await cliente.GetFromJsonAsync<JsonElement>($"{EscenarioGerente.Base}/reportes/gerente/hallazgos?{alcance}", ct);
        var pendientes = cartera.GetProperty("pendientes").GetInt32();
        texto.Should().Contain("Gestora de prueba").And.Contain("1 de septiembre al 9 de octubre de 2026").And.Contain("GZL987").And.Contain("Gestión jurídica");
        texto.Should().Contain($"A hoy, Gestora de prueba tiene {pendientes} comparendo{(pendientes == 1 ? "" : "s")} pendiente");
        foreach (var h in hallazgos.GetProperty("hallazgos").EnumerateArray())
            texto.Should().Contain(h.GetProperty("titulo").GetString());
    }
}
