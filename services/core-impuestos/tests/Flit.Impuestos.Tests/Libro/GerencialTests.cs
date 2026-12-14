using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Impuestos.Api.Modulos.Reportes;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Libro;
using Flit.Impuestos.Tests.Flota;
using Flit.Impuestos.Tests.Resultados;
using FluentAssertions;
using Xunit;

namespace Flit.Impuestos.Tests.Libro;

/// <summary>
/// HU #14959 (F1, F3, F4, F5, F6) — vistas gerenciales sobre el libro mayor: permiso <c>impuestos.gerencial.ver</c> y vista global
/// auditada del Super Admin; KPIs con cascada y mezcla de fuentes; descuento informado y recibos por vencer por departamento;
/// composición con «Exento / Sin obligación»; auditoría placa a placa con aislamiento y exportación; presupuesto anual.
/// </summary>
/// <example>
/// <code>
/// using var json = await GetAsync(api, Admin(api, flota.Empresa), "/kpis?anio=2026", ct);
/// </code>
/// </example>
public sealed class GerencialTests
{
    private const string Base = "/api/v1/impuestos/gerencial";
    private const int Anio = 2026;

    [Fact]
    public async Task F1_global_del_super_admin_con_auditoria_y_gestor_sin_permiso()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "GLB001");
        await EntornoLibro.ObligacionAsync(flota, 0, Anio, ct);

        using var sa = await GetAsync(api, api.Token(superAdmin: true, tipoEmpresa: "FLIT"), $"/kpis?anio={Anio}", ct);
        sa.RootElement.GetProperty("alcance").GetProperty("global").GetBoolean().Should().BeTrue();
        sa.RootElement.GetProperty("cascada").GetProperty("pendiente").GetDecimal().Should().BeGreaterThanOrEqualTo(884_000m);
        var auditadas = await SqlFlota.FilasAsync(api, "SELECT 1 FROM impuestos.auditoria_lectura_backoffice WHERE tenant_id = @t AND recurso = 'gerencial'", ct, ("t", flota.Empresa));
        auditadas.Should().NotBeEmpty();

        using var gestor = await api.Cliente(api.Token(empresa: flota.Empresa, permisos: [Permisos.ReportesVer], roles: ["gestor_impuestos"])).GetAsync(Base + "/kpis", ct);
        gestor.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        Permisos.RolesPorDefecto.Single(r => r.Codigo == "admin_impuestos").Permisos.Should().Contain(Permisos.GerencialVer);
    }

    [Fact]
    public async Task F3_cascada_mezcla_de_fuentes_y_sin_presupuesto()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "CAS001", "CAS002");

        using var sin = await GetAsync(api, Admin(api, flota.Empresa), $"/kpis?anio={Anio}", ct);
        sin.RootElement.GetProperty("sinPresupuesto").GetBoolean().Should().BeTrue();
        Kpi(sin, "EJECUCION_PRESUPUESTAL").GetProperty("valor").ValueKind.Should().Be(JsonValueKind.Null);

        await EntornoLibro.ObligacionAsync(flota, 0, Anio, ct, o =>
        {
            o.Estado = EstadosObligacion.Pagada; o.TotalInicial = 60_000_000m; o.TotalUltimo = 60_000_000m; o.ValorPagado = 60_000_000m;
            o.DescuentoUltimo = 5_000_000m; o.PagoFuente = FuentesPago.Inferido; o.FechaPago = new DateOnly(Anio, 4, 10);
        });
        await EntornoLibro.ObligacionAsync(flota, 1, Anio, ct, o => { o.TotalInicial = 20_000_000m; o.TotalUltimo = 20_000_000m; o.DescuentoUltimo = 0m; });
        (await Admin(api, flota.Empresa).PutAsJsonAsync($"{Base}/presupuestos/{Anio}", new { monto = 100_000_000m }, ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        using var json = await GetAsync(api, Admin(api, flota.Empresa), $"/kpis?anio={Anio}", ct);

        var cascada = json.RootElement.GetProperty("cascada");
        cascada.GetProperty("presupuesto").GetDecimal().Should().Be(100_000_000m);
        cascada.GetProperty("liquidado").GetDecimal().Should().Be(80_000_000m);
        cascada.GetProperty("descuentoInformado").GetDecimal().Should().Be(5_000_000m);
        cascada.GetProperty("pagado").GetDecimal().Should().Be(60_000_000m);
        cascada.GetProperty("pendiente").GetDecimal().Should().Be(20_000_000m);
        foreach (var k in json.RootElement.GetProperty("kpis").EnumerateArray())
        {
            var mezcla = k.GetProperty("mezcla");
            mezcla.GetProperty("porcentajeInferido").ValueKind.Should().Be(JsonValueKind.Number);
            mezcla.GetProperty("porcentajeInformadoORegistrado").ValueKind.Should().Be(JsonValueKind.Number);
            mezcla.GetProperty("vigenciasSinDato").ValueKind.Should().Be(JsonValueKind.Number);
        }

        Kpi(json, "DESVIACION").GetProperty("mezcla").GetProperty("porcentajeInferido").GetDecimal().Should().Be(100m);
        json.RootElement.GetProperty("serieMensual").EnumerateArray().Single(m => m.GetProperty("mes").GetString() == "2026-04")
            .GetProperty("pagadoInferidoAcum").GetDecimal().Should().Be(60_000_000m);
        cascada.GetProperty("liquidadoPleno").GetDecimal().Should().Be(1_600_000m);
        cascada.GetProperty("descuentoCapturado").GetDecimal().Should().Be(5_000_000m);
        json.RootElement.GetProperty("totalPlacas").GetInt32().Should().Be(2);
        json.RootElement.GetProperty("fechaCorte").ValueKind.Should().Be(JsonValueKind.String);
        json.RootElement.GetProperty("ejecucion").GetProperty("holgura").GetDecimal().Should().Be(20_000_000m);
    }

    [Fact]
    public async Task F4_recibos_por_vencer_departamentos_sin_dato_y_composicion()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var placas = Enumerable.Range(1, 14).Select(i => $"RPV{i:D3}").ToArray();
        var flota = await EntornoFlota.CrearAsync(api, ct, placas);
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-5));
        for (var i = 0; i < 12; i++)
            await EntornoLibro.ObligacionAsync(flota, i, Anio, ct, o => { o.VencimientoRecibo = hoy.AddDays(6); o.TotalUltimo = 14_200_000m / 12; });
        await EntornoLibro.ObligacionAsync(flota, 12, Anio, ct, o => { o.DepartamentoCodigo = "50"; o.VencimientoRecibo = null; });
        await EntornoLibro.ObligacionAsync(flota, 13, Anio, ct, o => { o.DepartamentoCodigo = "11"; o.DescuentoUltimo = null; o.Estado = EstadosObligacion.SinObligacion; });

        using var json = await GetAsync(api, Admin(api, flota.Empresa), $"/descuentos?anio={Anio}", ct);
        var deptos = json.RootElement.GetProperty("porDepartamento").EnumerateArray().ToList();
        var antioquia = deptos.Single(d => d.GetProperty("departamento").GetProperty("codigo").GetString() == "05");
        antioquia.GetProperty("recibosPorVencer").GetInt32().Should().Be(12);
        antioquia.GetProperty("montoPorVencer").GetDecimal().Should().BeApproximately(14_200_000m, 1m);
        deptos.Single(d => d.GetProperty("departamento").GetProperty("codigo").GetString() == "50").GetProperty("sinFechaLimite").GetBoolean().Should().BeTrue();
        deptos.Single(d => d.GetProperty("departamento").GetProperty("codigo").GetString() == "11").GetProperty("sinDatoDescuento").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("recibosPorVencer").GetArrayLength().Should().Be(12);

        using var comp = await GetAsync(api, Admin(api, flota.Empresa), $"/composicion?anio={Anio}", ct);
        comp.RootElement.GetProperty("totalPlacas").GetInt32().Should().Be(14);
        comp.RootElement.GetProperty("porServicio").EnumerateArray().Should().Contain(g => g.GetProperty("clave").GetString() == "EXENTO_SIN_OBLIGACION");
        comp.RootElement.TryGetProperty("porEnergia", out _).Should().BeTrue();
        comp.RootElement.TryGetProperty("porAntiguedad", out _).Should().BeTrue();
    }

    [Fact]
    public async Task F5_auditoria_con_buscador_aislamiento_y_exportacion()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var a = await EntornoFlota.CrearAsync(api, ct, "AUD123", "XYZ999");
        var b = await EntornoFlota.CrearAsync(api, ct, "AUD123");
        await EntornoLibro.ObligacionAsync(a, 0, Anio, ct, o => { o.Estado = EstadosObligacion.Pagada; o.PagoFuente = FuentesPago.Portal; o.ValorPagado = 800_000m; });
        await EntornoLibro.ObligacionAsync(a, 1, Anio, ct);
        await EntornoLibro.ObligacionAsync(b, 0, Anio, ct);

        using var json = await GetAsync(api, Admin(api, a.Empresa), $"/auditoria?anio={Anio}&placa=AUD", ct);

        var items = json.RootElement.GetProperty("items").EnumerateArray().ToList();
        items.Should().ContainSingle();
        items[0].GetProperty("placa").GetString().Should().Be("AUD123");
        items[0].GetProperty("estado").GetString().Should().Be("PAGADA");
        items[0].GetProperty("fuentePago").GetString().Should().Be("PORTAL");
        items[0].GetProperty("aperturaItemId").GetGuid().Should().Be(a.Items[0].Id);
        items[0].GetProperty("empresa").GetProperty("id").GetGuid().Should().Be(a.Empresa);
        items[0].GetProperty("impuestoPleno").GetDecimal().Should().Be(800_000m);
        items[0].GetProperty("diferencia").GetDecimal().Should().Be(0m);
        items[0].GetProperty("tipoDiferencia").ValueKind.Should().Be(JsonValueKind.Null);

        using var todo = await GetAsync(api, Admin(api, a.Empresa), $"/auditoria?anio={Anio}&pageSize=1&page=2", ct);
        todo.RootElement.GetProperty("total").GetInt32().Should().Be(2, "sin placa ni q es el listado completo");
        todo.RootElement.GetProperty("items").GetArrayLength().Should().Be(1);
        using var q = await GetAsync(api, Admin(api, a.Empresa), $"/auditoria?anio={Anio}&q=xyz", ct);
        q.RootElement.GetProperty("items").EnumerateArray().Single().GetProperty("placa").GetString().Should().Be("XYZ999");

        using var excel = await Admin(api, a.Empresa).GetAsync($"{Base}/auditoria/excel?anio={Anio}", ct);
        excel.StatusCode.Should().Be(HttpStatusCode.OK);
        excel.Headers.Contains(ExportacionFlota.CabeceraId).Should().BeTrue();
        var partes = ExportacionFlota.Excel("gerencial-auditoria", [new ColumnaReporteDto("placa", "Placa")],
            Enumerable.Range(0, 60_000).Select(i => new[] { new CeldaReporte($"P{i}") }), 60_000, Guid.NewGuid(), ct);
        partes.ContentType.Should().Be("application/zip", "60.000 filas van en 2 partes (D15)");
    }

    [Fact]
    public async Task F6_presupuesto_anual_con_quien_y_cuando_monto_invalido_y_sin_permiso()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await Ejecucion.EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);

        using var r = await Admin(api, empresa).PutAsJsonAsync($"{Base}/presupuestos/{Anio}", new { monto = 100_000_000m }, ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        using var leido = await GetAsync(api, Admin(api, empresa).DefaultRequestHeaders.Authorization!.Parameter!, $"/presupuestos/{Anio}", ct);
        leido.RootElement.GetProperty("monto").GetDecimal().Should().Be(100_000_000m);
        leido.RootElement.GetProperty("actualizadoPor").GetString().Should().NotBeNullOrWhiteSpace();
        leido.RootElement.GetProperty("actualizadoEn").ValueKind.Should().Be(JsonValueKind.String);

        using var cero = await Admin(api, empresa).PutAsJsonAsync($"{Base}/presupuestos/{Anio}", new { monto = 0 }, ct);
        cero.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var error = JsonDocument.Parse(await cero.Content.ReadAsStringAsync(ct));
        error.RootElement.GetProperty("code").GetString().Should().Be("PRESUPUESTO_INVALIDO");
        error.RootElement.GetProperty("error").GetString().Should().Be("El presupuesto debe ser mayor que cero");

        using var gestor = await api.Cliente(api.Token(empresa: empresa, permisos: [Permisos.GerencialVer], roles: ["gestor_impuestos"]))
            .PutAsJsonAsync($"{Base}/presupuestos/{Anio}", new { monto = 5m }, ct);
        gestor.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private static HttpClient Admin(Api.ApiDePrueba api, Guid empresa) => api.Cliente(Token(api, empresa));

    private static string Token(Api.ApiDePrueba api, Guid empresa) => api.Token(
        empresa: empresa, roles: ["admin_impuestos"],
        permisos: [Permisos.GerencialVer, Permisos.GerencialPresupuestoEditar, Permisos.GerencialPagosRegistrar, Permisos.ReportesVer]);

    private static async Task<JsonDocument> GetAsync(Api.ApiDePrueba api, HttpClient cliente, string ruta, CancellationToken ct)
    {
        using var r = await cliente.GetAsync(Base + ruta, ct);
        var cuerpo = await r.Content.ReadAsStringAsync(ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, cuerpo);
        return JsonDocument.Parse(cuerpo);
    }

    private static Task<JsonDocument> GetAsync(Api.ApiDePrueba api, string token, string ruta, CancellationToken ct) => GetAsync(api, api.Cliente(token), ruta, ct);

    private static JsonElement Kpi(JsonDocument json, string codigo) =>
        json.RootElement.GetProperty("kpis").EnumerateArray().Single(k => k.GetProperty("codigo").GetString() == codigo);
}
