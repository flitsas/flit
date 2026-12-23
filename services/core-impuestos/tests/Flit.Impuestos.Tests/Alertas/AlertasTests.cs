using System.Net;
using System.Text.Json;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Tests.Flota;
using Flit.Impuestos.Tests.Resultados;
using FluentAssertions;
using Xunit;

namespace Flit.Impuestos.Tests.Alertas;

/// <summary>
/// HU #14959 (G4) — <c>/alertas</c> con ventana y umbral por compañía (M8): solo placas cuya última ejecución sigue en el error dentro
/// de la ventana (24 h por defecto), reproceso detenido según el umbral (15 min por defecto), agrupado por código, paginado y sin corte
/// en 50; permiso <c>impuestos.alertas.ver</c>.
/// </summary>
/// <example>
/// <code>
/// using var json = await LeerAsync(api, flota.Empresa, "?tipo=ERROR_RECIENTE", ct);
/// </code>
/// </example>
public sealed class AlertasTests
{
    private const string Ruta = "/api/v1/impuestos/alertas";

    [Fact]
    public async Task G4_solo_fallas_recientes_y_vigentes()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "CAP001", "CAP002", "CAP003", "CAP004", "CAP005", "CAP006", "CAP007");
        for (var i = 0; i < 7; i++)
            await ErrorAsync(api, flota.Items[i].Id, "captcha_blocked", i < 5 ? 30 * 60 : 120, ct);

        using var json = await LeerAsync(api, flota.Empresa, "?tipo=ERROR_RECIENTE", ct);

        var alerta = json.RootElement.GetProperty("items").EnumerateArray().Single();
        alerta.GetProperty("codigo").GetString().Should().Be("captcha_blocked");
        alerta.GetProperty("conteo").GetInt32().Should().Be(2);
        alerta.GetProperty("placas").EnumerateArray().Select(p => p.GetString()).Should().BeEquivalentTo(["CAP006", "CAP007"]);
    }

    [Fact]
    public async Task G4_umbral_de_reproceso_detenido_de_la_compania()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "DET001", "DET002");
        await SqlFlota.EjecutarAsync(api, "UPDATE impuestos.configuracion_empresa SET alertas_umbral_reproceso_minutos = 30 WHERE tenant_id = @t", ct, ("t", flota.Empresa));
        await EnVueloAsync(api, flota.Items[0].Id, 20, ct);
        await EnVueloAsync(api, flota.Items[1].Id, 40, ct);

        using var json = await LeerAsync(api, flota.Empresa, "?tipo=REPROCESO_DETENIDO", ct);

        var alerta = json.RootElement.GetProperty("items").EnumerateArray().Single();
        alerta.GetProperty("placas").EnumerateArray().Select(p => p.GetString()).Should().Equal("DET002");
    }

    [Fact]
    public async Task G4_paginacion_sin_corte_en_50_y_permiso_propio()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var placas = Enumerable.Range(1, 60).Select(i => $"PGN{i:D3}").ToArray();
        var flota = await EntornoFlota.CrearAsync(api, ct, placas);
        await SqlFlota.EjecutarAsync(api, """
            UPDATE impuestos.liquidacion_items SET estado = 'ERROR', error_codigo = CASE WHEN fila % 2 = 0 THEN 'timeout' ELSE 'captcha_blocked' END,
              actualizado_en = now() - interval '1 hour' WHERE tenant_id = @t
            """, ct, ("t", flota.Empresa));

        using var todas = await LeerAsync(api, flota.Empresa, "?tipo=ERROR_RECIENTE", ct);
        todas.RootElement.GetProperty("items").EnumerateArray().Sum(a => a.GetProperty("placas").GetArrayLength()).Should().Be(60);
        using var pagina = await LeerAsync(api, flota.Empresa, "?tipo=ERROR_RECIENTE&pageSize=1&page=2", ct);
        pagina.RootElement.GetProperty("items").GetArrayLength().Should().Be(1);
        pagina.RootElement.GetProperty("total").GetInt32().Should().Be(2);
        using var contador = await LeerAsync(api, flota.Empresa, "/contador", ct);
        contador.RootElement.GetProperty("abiertas").GetInt32().Should().BeGreaterThanOrEqualTo(2);

        using var sin = await api.Cliente(api.Token(empresa: flota.Empresa, permisos: [Permisos.ConfiguracionVer])).GetAsync(Ruta, ct);
        sin.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        Permisos.RolesPorDefecto.Single(r => r.Codigo == "admin_impuestos").Permisos.Should().Contain(Permisos.AlertasVer);
    }

    internal static Task<int> ErrorAsync(Api.ApiDePrueba api, Guid item, string codigo, int minutos, CancellationToken ct) =>
        SqlFlota.EjecutarAsync(api, "UPDATE impuestos.liquidacion_items SET estado = 'ERROR', error_codigo = @c, actualizado_en = now() - make_interval(mins => @m) WHERE id = @i",
            ct, ("i", item), ("c", codigo), ("m", minutos));

    private static Task<int> EnVueloAsync(Api.ApiDePrueba api, Guid item, int minutos, CancellationToken ct) =>
        SqlFlota.EjecutarAsync(api, "UPDATE impuestos.liquidacion_items SET estado = 'ENVIADO', actualizado_en = now() - make_interval(mins => @m) WHERE id = @i",
            ct, ("i", item), ("m", minutos));

    private static async Task<JsonDocument> LeerAsync(Api.ApiDePrueba api, Guid empresa, string sufijo, CancellationToken ct)
    {
        using var r = await api.Cliente(api.Token(empresa: empresa, permisos: [Permisos.AlertasVer], roles: ["admin_impuestos"])).GetAsync(Ruta + sufijo, ct);
        var cuerpo = await r.Content.ReadAsStringAsync(ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, cuerpo);
        return JsonDocument.Parse(cuerpo);
    }
}
