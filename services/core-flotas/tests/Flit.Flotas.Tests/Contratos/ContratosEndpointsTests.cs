using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Flotas.Api;
using Flit.Flotas.Api.Modulos.Activos;
using Flit.Flotas.Api.Modulos.Contratos;
using Flit.Flotas.Api.Plataforma;
using Flit.Flotas.Tests.Apoyo;
using FluentAssertions;
using Xunit;

namespace Flit.Flotas.Tests.Contratos;

/// <summary>
/// Contratos y recobro (F3, ADR-0102) de punta a punta: carga de contratos, atribución del comparendo al contrato vigente su fecha,
/// pasos de recobro, cumplimiento por contrato, indicadores de gerencia, permisos y aislamiento entre empresas.
/// </summary>
public sealed class ContratosEndpointsTests
{
    private const string Flota = Program.Prefijo + "/flota";
    private const string Activos = Program.Prefijo + "/activos";
    private const string Contratos = Program.Prefijo + "/contratos";
    private static readonly string[] Todo =
        [Permisos.FlotaVer, Permisos.FlotaGestionar, Permisos.ActivosVer, Permisos.ActivosGestionar, Permisos.ContratosVer, Permisos.ContratosGestionar];

    private static readonly string[] Uno = ["C-0001"];
    private static readonly string[] Invalido = ["x y"];

    private static async Task<JsonElement> Json(HttpResponseMessage r, CancellationToken ct) => await r.Content.ReadFromJsonAsync<JsonElement>(ct);

    private static async Task<ApiDePrueba> ApiAsync()
    {
        var api = await ApiDePrueba.ConBaseAsync();
        if (api.Omitir is not null)
        {
            var motivo = api.Omitir;
            await api.DisposeAsync();
            Assert.Skip(motivo);
        }

        return api;
    }

    private static DateOnly Hoy() => Flit.Flotas.Api.Modulos.Flota.FlotaEndpoints.Hoy(TimeProvider.System);

    private static string Dia(int desdeHoy) => Hoy().AddDays(desdeHoy).ToString("yyyy-MM-dd");

    private static Task<HttpResponseMessage> Cargar(HttpClient c, bool agregar, object[] filas, CancellationToken ct) =>
        c.PostAsJsonAsync(Contratos + "/carga", new { agregar, filas }, ct);

    [Fact]
    public async Task Cargar_contratos_agrega_actualiza_y_avisa_de_las_placas_fuera_de_la_flota()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        await c.PostAsJsonAsync(Flota + "/vehiculos", new { placas = "ABC123" }, ct);

        var primera = await Json(await Cargar(c, false, [
            new { placa = "abc-123", referencia = "CT-1", desde = Dia(-100), hasta = Dia(100) },
            new { placa = "ZZZ999", referencia = "CT-2", desde = Dia(-10), hasta = (string?)null },
        ], ct), ct);
        var segunda = await Json(await Cargar(c, true, [
            new { placa = "ABC123", referencia = "CT-1", desde = Dia(-100), hasta = (string?)null },
            new { placa = "ZZZ999", referencia = "CT-2", desde = Dia(-10), hasta = (string?)null },
        ], ct), ct);

        primera.GetProperty("nuevos").GetInt32().Should().Be(2);
        primera.GetProperty("fueraDeFlota").EnumerateArray().Select(x => x.GetString()).Should().Equal("ZZZ999");
        segunda.GetProperty("actualizados").GetInt32().Should().Be(2);
        segunda.GetProperty("agregados").GetInt32().Should().Be(1, "ZZZ999 se agregó a la flota");
        segunda.GetProperty("fueraDeFlota").GetArrayLength().Should().Be(0);
        var lista = await Json(await c.GetAsync(Contratos + "/", ct), ct);
        lista.GetProperty("total").GetInt32().Should().Be(2);
        lista.GetProperty("contratos").EnumerateArray().Should().OnlyContain(x => x.GetProperty("vigente").GetBoolean());
    }

    [Fact]
    public async Task Rechaza_contratos_con_fechas_o_referencias_invalidas()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));

        (await Cargar(c, false, [new { placa = "ABC123", referencia = "CT-1", desde = Dia(-1), hasta = Dia(-5) }], ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Cargar(c, false, [new { placa = "ABC123", referencia = "  ", desde = Dia(-1), hasta = (string?)null }], ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Cargar(c, false, [new { placa = "A", referencia = "CT-1", desde = Dia(-1), hasta = (string?)null }], ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Cargar(c, false, [], ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task El_comparendo_se_atribuye_al_contrato_vigente_el_dia_de_la_infraccion()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        await c.PostAsJsonAsync(Flota + "/vehiculos", new { placas = "ABC123" }, ct);
        await Cargar(c, false, [
            new { placa = "ABC123", referencia = "VIEJO", desde = Dia(-400), hasta = Dia(-200) },
            new { placa = "ABC123", referencia = "NUEVO", desde = Dia(-100), hasta = (string?)null },
        ], ct);
        api.Comparendos.Agregar("C-0001", "ABC123", Hoy().AddDays(-300), 500000m);   // contrato VIEJO
        api.Comparendos.Agregar("C-0002", "ABC123", Hoy().AddDays(-20), 300000m);    // contrato NUEVO
        api.Comparendos.Agregar("C-0003", "ABC123", Hoy().AddDays(-150), 200000m);   // sin contrato ese día

        async Task<string[]> Numeros(string estado) =>
            (await Json(await c.GetAsync($"{Contratos}/recobro?estado={estado}", ct), ct)).GetProperty("filas").EnumerateArray().Select(f => f.GetProperty("numero").GetString()!).ToArray();

        (await Numeros("por_cobrar")).Should().BeEquivalentTo("C-0001", "C-0002");
        (await Numeros("sin_contrato")).Should().Equal("C-0003");
        var resumen = await Json(await c.GetAsync(Contratos + "/resumen", ct), ct);
        resumen.GetProperty("porCobrar").GetProperty("valor").GetDecimal().Should().Be(800000m);
        resumen.GetProperty("sinContrato").GetProperty("n").GetInt32().Should().Be(1);
        var lista = await Json(await c.GetAsync(Contratos + "/", ct), ct);
        lista.GetProperty("contratos").EnumerateArray().First(x => x.GetProperty("referencia").GetString() == "VIEJO").GetProperty("comparendos").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task El_recobro_solo_avanza_por_los_pasos_permitidos()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        await c.PostAsJsonAsync(Flota + "/vehiculos", new { placas = "ABC123" }, ct);
        await Cargar(c, false, [new { placa = "ABC123", referencia = "CT-1", desde = Dia(-100), hasta = (string?)null }], ct);
        api.Comparendos.Agregar("C-0001", "ABC123", Hoy().AddDays(-20), 300000m);
        api.Comparendos.Agregar("C-0003", "ABC123", Hoy().AddDays(-200), 100000m);

        async Task<int> Marcar(string estado, params string[] numeros) =>
            (await Json(await c.PostAsJsonAsync(Contratos + "/recobro/marcar", new { numeros, estado, nota = "Cobrado por correo" }, ct), ct)).GetProperty("cambiados").GetInt32();

        (await Marcar("recuperado", "C-0001")).Should().Be(0, "por cobrar no pasa directo a recuperado");
        (await Marcar("cobrado", "C-0001", "C-0003", "C-9999")).Should().Be(1, "C-0003 no tiene contrato en su fecha y C-9999 no existe");
        (await Marcar("recuperado", "C-0001")).Should().Be(1);
        (await Marcar("por_cobrar", "C-0001")).Should().Be(0, "recuperado vuelve a cobrado, no a por cobrar");
        (await Marcar("cobrado", "C-0001")).Should().Be(1);
        (await Marcar("por_cobrar", "C-0001")).Should().Be(1);
        (await c.PostAsJsonAsync(Contratos + "/recobro/marcar", new { numeros = Uno, estado = "raro" }, ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await c.PostAsJsonAsync(Contratos + "/recobro/marcar", new { numeros = Invalido, estado = "cobrado" }, ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var cobrado = await Json(await c.GetAsync(Contratos + "/recobro?estado=por_cobrar", ct), ct);
        cobrado.GetProperty("total").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task Cumplimiento_e_indicadores_reunen_riesgo_contratos_y_recobro()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        await c.PostAsJsonAsync(Flota + "/vencimientos", new
        {
            agregar = true,
            filas = new[] { new { placa = "ABC123", soat = Dia(-5), rtm = Dia(200) }, new { placa = "DEF456", soat = Dia(200), rtm = Dia(200) }, new { placa = "GHI789", soat = Dia(200), rtm = Dia(200) } },
        }, ct);
        await Cargar(c, false, [
            new { placa = "ABC123", referencia = "CT-A", desde = Dia(-100), hasta = (string?)null },
            new { placa = "DEF456", referencia = "CT-A", desde = Dia(-100), hasta = (string?)null },
            new { placa = "GHI789", referencia = "CT-B", desde = Dia(-100), hasta = (string?)null },
        ], ct);
        api.Senales.Poner("DEF456", new SenalesDePlaca(Pendientes: 2, ValorPendiente: 900000m));
        api.Comparendos.Agregar("C-0001", "GHI789", Hoy().AddDays(-20), 300000m);

        var cumplimiento = await Json(await c.GetAsync(Contratos + "/cumplimiento", ct), ct);
        var filas = cumplimiento.GetProperty("filas").EnumerateArray().ToList();
        filas.Select(f => f.GetProperty("referencia").GetString()).Should().Equal("CT-A", "CT-B");
        filas[0].GetProperty("nivel").GetString().Should().Be("alto", "ABC123 tiene el SOAT vencido");
        filas[0].GetProperty("placas").EnumerateArray().Select(p => p.GetString()).Should().Equal("ABC123", "DEF456");
        filas[0].GetProperty("pendientes").GetInt32().Should().Be(2);
        filas[0].GetProperty("documentosVencidos").GetInt32().Should().Be(1);
        filas[1].GetProperty("porCobrar").GetProperty("valor").GetDecimal().Should().Be(300000m);
        cumplimiento.GetProperty("cuentas").GetProperty("alto").GetInt32().Should().Be(1);
        (await c.GetAsync(Contratos + "/cumplimiento?nivel=bajo", ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        var ind = await Json(await c.GetAsync(Activos + "/indicadores", ct), ct);
        ind.GetProperty("exposicion").GetProperty("vehiculos").GetInt32().Should().Be(1);
        ind.GetProperty("exposicion").GetProperty("valor").GetDecimal().Should().Be(900000m);
        ind.GetProperty("exposicion").GetProperty("base").GetInt32().Should().Be(3);
        ind.GetProperty("documentos").GetProperty("vencidos").GetInt32().Should().Be(1);
        ind.GetProperty("recobro").GetProperty("porCobrar").GetDecimal().Should().Be(300000m);
        ind.GetProperty("contratos").GetInt32().Should().Be(2);
        ind.GetProperty("contratosEnCausal").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task Con_contratos_cargados_un_vehiculo_sin_contrato_vigente_sube_a_riesgo_medio()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        await c.PostAsJsonAsync(Flota + "/vehiculos", new { placas = "ABC123 DEF456" }, ct);

        (await Json(await c.GetAsync(Activos + "/vehiculos?nivel=bajo", ct), ct)).GetProperty("total").GetInt32().Should().Be(2, "sin contratos no hay alerta");
        await Cargar(c, false, [new { placa = "ABC123", referencia = "CT-1", desde = Dia(-100), hasta = Dia(-10) }], ct);

        var medio = await Json(await c.GetAsync(Activos + "/vehiculos?motivo=sin_contrato", ct), ct);
        medio.GetProperty("filas").EnumerateArray().Select(f => f.GetProperty("placa").GetString()).Should().BeEquivalentTo("ABC123", "DEF456");
    }

    [Fact]
    public async Task Quitar_un_contrato_y_aislamiento_entre_empresas()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var a = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        using var b = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        await Cargar(a, false, [new { placa = "ABC123", referencia = "CT-1", desde = Dia(-100), hasta = (string?)null }], ct);
        var id = (await Json(await a.GetAsync(Contratos + "/", ct), ct)).GetProperty("contratos")[0].GetProperty("id").GetGuid();

        (await Json(await b.GetAsync(Contratos + "/", ct), ct)).GetProperty("total").GetInt32().Should().Be(0);
        (await b.DeleteAsync($"{Contratos}/{id}", ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await a.DeleteAsync($"{Contratos}/{id}", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Json(await a.GetAsync(Contratos + "/", ct), ct)).GetProperty("total").GetInt32().Should().Be(0);
    }

    [Fact]
    public async Task Permisos_de_contratos()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        var empresa = Guid.NewGuid();
        using var soloVer = api.Cliente(api.Token(empresa, [Permisos.ContratosVer]));
        using var sinContratos = api.Cliente(api.Token(empresa, [Permisos.FlotaVer, Permisos.ActivosVer, Permisos.ActivosGestionar]));

        (await soloVer.GetAsync(Contratos + "/resumen", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await soloVer.PostAsJsonAsync(Contratos + "/carga", new { filas = new[] { new { placa = "ABC123", referencia = "X", desde = Dia(-1) } } }, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await soloVer.PostAsJsonAsync(Contratos + "/recobro/marcar", new { numeros = Uno, estado = "cobrado" }, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await sinContratos.GetAsync(Contratos + "/cumplimiento", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await sinContratos.GetAsync(Activos + "/indicadores", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
