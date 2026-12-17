using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Flotas.Api;
using Flit.Flotas.Api.Modulos.Activos;
using Flit.Flotas.Api.Plataforma;
using Flit.Flotas.Tests.Apoyo;
using FluentAssertions;
using Xunit;

namespace Flit.Flotas.Tests.Conductores;

/// <summary>
/// Conductores (F4, ADR-0102) de punta a punta: códigos internos sin datos personales, carga de licencias y asignaciones,
/// atribución del comparendo al conductor que tenía el vehículo ese día, permisos y aislamiento entre empresas.
/// </summary>
public sealed class ConductoresEndpointsTests
{
    private const string Flota = Program.Prefijo + "/flota";
    private const string Conductores = Program.Prefijo + "/conductores";
    private static readonly string[] Todo = [Permisos.FlotaVer, Permisos.FlotaGestionar, Permisos.ConductoresVer, Permisos.ConductoresGestionar];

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

    private static Task<HttpResponseMessage> Cargar(HttpClient c, object[] asignaciones, object[] licencias, CancellationToken ct) =>
        c.PostAsJsonAsync(Conductores + "/carga", new { asignaciones, licencias }, ct);

    [Theory]
    [InlineData("C-014", true)]
    [InlineData("OP.7", true)]
    [InlineData("1032456789", false)]
    [InlineData("1.032.456", false)]
    [InlineData("Juan Perez", false)]
    [InlineData("JUAN", false)]
    [InlineData("", false)]
    public void Solo_son_codigos_internos_los_que_no_parecen_nombres_ni_documentos(string codigo, bool esperado) =>
        Validacion.EsCodigoInterno(codigo.ToUpperInvariant()).Should().Be(esperado);

    [Fact]
    public async Task Rechaza_conductores_que_parecen_personas_o_datos_invalidos()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));

        (await Cargar(c, [new { placa = "ABC123", conductor = "1032456789", desde = Dia(-5), hasta = (string?)null }], [], ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Cargar(c, [new { placa = "ABC123", conductor = "Juan Perez 1", desde = Dia(-5), hasta = (string?)null }], [], ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Cargar(c, [new { placa = "ABC123", conductor = "C-1", desde = Dia(-5), hasta = Dia(-9) }], [], ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Cargar(c, [], [new { conductor = "C-1", categoria = "Z9", vence = Dia(30) }], ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Cargar(c, [], [], ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Carga_conductores_licencias_y_asignaciones_sin_repetir_y_sin_borrar_lo_ya_guardado()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));

        var primera = await Json(await Cargar(c,
            [new { placa = "abc-123", conductor = "c-01", desde = Dia(-100), hasta = (string?)null }],
            [new { conductor = "C-01", categoria = "B1", vence = Dia(10) }, new { conductor = "C-02", categoria = (string?)null, vence = Dia(-3) }], ct), ct);
        var segunda = await Json(await Cargar(c,
            [new { placa = "ABC123", conductor = "C-01", desde = Dia(-100), hasta = Dia(-20) }],
            [new { conductor = "C-01", categoria = (string?)null, vence = (string?)null }], ct), ct);

        primera.GetProperty("conductoresNuevos").GetInt32().Should().Be(2);
        primera.GetProperty("asignaciones").GetInt32().Should().Be(1);
        segunda.GetProperty("conductoresNuevos").GetInt32().Should().Be(0);
        var resumen = await Json(await c.GetAsync(Conductores + "/resumen", ct), ct);
        resumen.GetProperty("conductores").GetInt32().Should().Be(2);
        resumen.GetProperty("vencidas").GetInt32().Should().Be(1);
        resumen.GetProperty("porVencer").GetInt32().Should().Be(1, "C-01 conserva su licencia: una fila vacía no la borra");
        resumen.GetProperty("asignados").GetInt32().Should().Be(0, "la asignación terminó hace 20 días");
        var lista = await Json(await c.GetAsync(Conductores + "/?q=c-01", ct), ct);
        lista.GetProperty("total").GetInt32().Should().Be(1);
        lista.GetProperty("filas")[0].GetProperty("categoria").GetString().Should().Be("B1");
    }

    [Fact]
    public async Task Atribuye_cada_comparendo_al_conductor_que_tenia_el_vehiculo_ese_dia()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        await c.PostAsJsonAsync(Flota + "/vehiculos", new { placas = "ABC123, DEF456" }, ct);
        await Cargar(c,
            [
                new { placa = "ABC123", conductor = "C-01", desde = Dia(-100), hasta = Dia(-50) },
                new { placa = "ABC123", conductor = "C-02", desde = Dia(-49), hasta = (string?)null },
            ], [], ct);
        api.Comparendos.Agregar("K-1", "ABC123", Hoy().AddDays(-60), 400_000m, "Pendiente", "C14");
        api.Comparendos.Agregar("K-2", "ABC123", Hoy().AddDays(-10), 300_000m, "Pendiente", "C02");
        api.Comparendos.Agregar("K-3", "ABC123", Hoy().AddDays(-20), 100_000m, "Pagado", "C02");
        api.Comparendos.Agregar("K-4", "DEF456", Hoy().AddDays(-5), 200_000m, "Pendiente", "C14");
        await Cargar(c, [new { placa = "DEF456", conductor = "C-03", desde = Dia(-2), hasta = (string?)null }], [], ct);

        var lista = await Json(await c.GetAsync(Conductores + "/", ct), ct);
        var porCodigo = lista.GetProperty("filas").EnumerateArray().ToDictionary(x => x.GetProperty("codigo").GetString()!);
        porCodigo["C-01"].GetProperty("total").GetInt32().Should().Be(1);
        porCodigo["C-01"].GetProperty("pendientes").GetInt32().Should().Be(1);
        porCodigo["C-02"].GetProperty("total").GetInt32().Should().Be(2);
        porCodigo["C-02"].GetProperty("valor").GetDecimal().Should().Be(300_000m, "solo suma lo pendiente");
        porCodigo["C-03"].GetProperty("total").GetInt32().Should().Be(0, "el comparendo de DEF456 es anterior a su asignación");
        lista.GetProperty("filas")[0].GetProperty("codigo").GetString().Should().Be("C-02", "empatan en pendientes y C-02 tiene más comparendos en total");

        var resumen = await Json(await c.GetAsync(Conductores + "/resumen", ct), ct);
        resumen.GetProperty("atribuidos").GetInt32().Should().Be(3);
        resumen.GetProperty("atribuidosPendientes").GetInt32().Should().Be(2);
        resumen.GetProperty("sinConductor").GetInt32().Should().Be(1, "K-4 es de una placa con asignaciones, pero anterior a la del conductor");
        var suyos = await Json(await c.GetAsync(Conductores + "/c-02/comparendos", ct), ct);
        suyos.EnumerateArray().Select(x => x.GetProperty("numero").GetString()).Should().Equal("K-2", "K-3");
        (await Json(await c.GetAsync(Conductores + "/?ver=con_pendientes", ct), ct)).GetProperty("total").GetInt32().Should().Be(2);
    }

    [Fact]
    public async Task Retirar_un_conductor_borra_sus_asignaciones_y_deja_de_atribuirle_comparendos()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        await c.PostAsJsonAsync(Flota + "/vehiculos", new { placas = "ABC123" }, ct);
        await Cargar(c, [new { placa = "ABC123", conductor = "C-01", desde = Dia(-30), hasta = (string?)null }], [], ct);
        api.Comparendos.Agregar("K-1", "ABC123", Hoy().AddDays(-5), 100_000m, "Pendiente", "C02");

        (await c.DeleteAsync(Conductores + "/C-01", ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await Json(await c.GetAsync(Conductores + "/resumen", ct), ct)).GetProperty("atribuidos").GetInt32().Should().Be(0);
        (await c.DeleteAsync(Conductores + "/C-01", ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Pide_el_permiso_de_conductores_y_aisla_a_cada_empresa()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var a = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        using var b = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        using var soloVer = api.Cliente(api.Token(Guid.NewGuid(), [Permisos.ConductoresVer]));
        using var sinPermiso = api.Cliente(api.Token(Guid.NewGuid(), [Permisos.FlotaVer]));
        await Cargar(a, [new { placa = "ABC123", conductor = "C-01", desde = Dia(-30), hasta = (string?)null }], [new { conductor = "C-01", categoria = "C1", vence = Dia(5) }], ct);

        (await soloVer.GetAsync(Conductores + "/resumen", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await soloVer.PostAsJsonAsync(Conductores + "/carga", new { asignaciones = Array.Empty<object>(), licencias = new[] { new { conductor = "C-9", categoria = "B1", vence = Dia(9) } } }, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await soloVer.DeleteAsync(Conductores + "/C-01", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await sinPermiso.GetAsync(Conductores + "/", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await Json(await b.GetAsync(Conductores + "/resumen", ct), ct)).GetProperty("conductores").GetInt32().Should().Be(0);
        (await Json(await b.GetAsync(Conductores + "/", ct), ct)).GetProperty("total").GetInt32().Should().Be(0);
        (await b.DeleteAsync(Conductores + "/C-01", ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
