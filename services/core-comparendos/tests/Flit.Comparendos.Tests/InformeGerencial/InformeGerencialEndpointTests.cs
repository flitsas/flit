using System.Net;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Tests.Api;
using FluentAssertions;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.InformeGerencial;

/// <summary>
/// HU #14984 — borde de <c>GET /reportes/informe-gerencial.pdf</c> sobre la API de verdad con Postgres: permiso, módulo de reportes,
/// otra empresa, SuperAdmin sin empresa y rango. La generación con datos reales se prueba al integrar los métodos de S1.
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
}
