using System.Net;
using System.Text.Json;
using Flit.Impuestos.Api;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Liquidaciones;
using Flit.Impuestos.Tests.Api;
using Flit.Impuestos.Tests.Ejecucion;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using M = Flit.Impuestos.Tests.Liquidaciones.EntornoMasiva;
using R = Flit.Impuestos.Tests.Resultados.EntornoResultados;

namespace Flit.Impuestos.Tests.Flota;

/// <summary>
/// HU #14959 (C3) — la capa del fallo viaja en el DTO del ítem como <c>capa</c> (y <c>capaFallo</c>, alias de 1.3.x) junto con
/// <c>errorCodigo</c> y <c>errorClase</c>: RUNT en datos incompletos, IMPUESTO en un error del scraper y null en un parcial.
/// </summary>
/// <example>
/// <code>
/// var (empresa, lote, item) = await SembrarAsync(api, ct);
/// await R.AplicarAsync(api, empresa, item, R.Consulta("c-1", status: "failed", errorCode: "captcha_blocked"), ct);
/// </code>
/// </example>
public sealed class CapaFalloApiTests
{
    private static readonly string[] Ver = [Permisos.LiquidacionesVer];

    [Fact]
    public async Task C3_datos_incompletos_del_runt_viaja_con_capa_runt_y_error()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await M.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, lote, item) = await SembrarAsync(api, ct);
        await using (var db = api.Contexto(empresa))
        {
            await db.Set<LiquidacionItem>().Where(i => i.Id == item).ExecuteUpdateAsync(s => s
                .SetProperty(i => i.Estado, EstadoItem.DatosIncompletos)
                .SetProperty(i => i.CampoFaltante, "documentNumber")
                .SetProperty(i => i.CapaFallo, CapaFallo.Runt), ct);
        }

        var d = await DetalleAsync(api, empresa, lote, item, ct);

        d.GetProperty("capa").GetString().Should().Be("RUNT");
        d.GetProperty("capaFallo").GetString().Should().Be("RUNT");
        d.TryGetProperty("errorCodigo", out _).Should().BeTrue();
        d.TryGetProperty("errorClase", out _).Should().BeTrue();
    }

    [Fact]
    public async Task C3_error_del_scraper_es_capa_impuesto()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await M.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, lote, item) = await SembrarAsync(api, ct);

        await R.AplicarAsync(api, empresa, item, R.Consulta("c-1", status: "failed", errorCode: "captcha_blocked", errorMessage: "bloqueo"), ct);
        var d = await DetalleAsync(api, empresa, lote, item, ct);

        d.GetProperty("estado").GetString().Should().Be("ERROR");
        d.GetProperty("capa").GetString().Should().Be("IMPUESTO");
        d.GetProperty("errorCodigo").GetString().Should().Be("captcha_blocked");
        d.GetProperty("errorClase").GetString().Should().Be("REINTENTABLE");
    }

    [Fact]
    public async Task C3_parcial_es_exito_con_aviso_y_sin_capa()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await M.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, lote, item) = await SembrarAsync(api, ct);

        await R.AplicarAsync(api, empresa, item, R.Consulta("c-1", status: "partial", fileErrors: "[{\"fileId\":\"f1a2\",\"code\":\"pdf_download_failed\"}]"), ct);
        var d = await DetalleAsync(api, empresa, lote, item, ct);

        d.GetProperty("estado").GetString().Should().Be("EXITOSO");
        d.GetProperty("parcial").GetBoolean().Should().BeTrue();
        d.GetProperty("capa").ValueKind.Should().Be(JsonValueKind.Null);
    }

    private static async Task<JsonElement> DetalleAsync(ApiDePrueba api, Guid empresa, Guid lote, Guid item, CancellationToken ct)
    {
        var r = await api.Cliente(api.Token(empresa: empresa, permisos: Ver)).GetAsync($"{Program.Prefijo}/liquidaciones/{lote}/items/{item}", ct);
        var texto = await r.Content.ReadAsStringAsync(ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, texto);
        using var doc = JsonDocument.Parse(texto);
        return doc.RootElement.Clone();
    }

    private static async Task<(Guid Empresa, Guid Lote, Guid Item)> SembrarAsync(ApiDePrueba api, CancellationToken ct)
    {
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        var (lote, items) = await EntornoEjecucion.SembrarLoteAsync(api, empresa, ["LHQ479"], ct, EstadoItem.Enviado);
        await using var db = api.Contexto(empresa);
        await db.Set<LiquidacionItem>().Where(i => i.Id == items[0]).ExecuteUpdateAsync(s => s.SetProperty(i => i.ConsultaApiId, "c-1"), ct);
        return (empresa, lote, items[0]);
    }
}
