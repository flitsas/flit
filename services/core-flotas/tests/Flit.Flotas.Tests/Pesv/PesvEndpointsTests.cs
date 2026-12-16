using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Flotas.Api;
using Flit.Flotas.Api.Modulos.Pesv;
using Flit.Flotas.Api.Plataforma;
using Flit.Flotas.Tests.Apoyo;
using FluentAssertions;
using Xunit;

namespace Flit.Flotas.Tests.Pesv;

/// <summary>
/// PESV (F4, ADR-0102): nivel por tamaño (Res. 40595 de 2022), los 24 pasos, metas, plan anual, hallazgos, mediciones manuales y los
/// indicadores que calcula el sistema con siniestros y kilometraje de Flotas; permisos y aislamiento entre empresas.
/// </summary>
public sealed class PesvEndpointsTests
{
    private const string Flota = Program.Prefijo + "/flota";
    private const string Activos = Program.Prefijo + "/activos";
    private const string Pesv = Program.Prefijo + "/pesv";
    private static readonly string[] Todo = [Permisos.FlotaVer, Permisos.FlotaGestionar, Permisos.ActivosVer, Permisos.ActivosGestionar, Permisos.PesvVer, Permisos.PesvGestionar];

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

    private static int Anio() => Hoy().Year;

    private static string Enero1() => new DateOnly(Anio(), 1, 1).ToString("yyyy-MM-dd");

    private static JsonElement Indicador(JsonElement indicadores, int n) => indicadores.GetProperty("indicadores").EnumerateArray().Single(x => x.GetProperty("n").GetInt32() == n);

    private static double? Valor(JsonElement indicador, string periodo) =>
        indicador.GetProperty("valores").EnumerateArray().Single(x => x.GetProperty("periodo").GetString() == periodo).GetProperty("valor") is { ValueKind: JsonValueKind.Number } v ? v.GetDouble() : null;

    [Theory]
    [InlineData(1, 10, 1, null)]
    [InlineData(1, 11, 1, "basico")]
    [InlineData(1, 1, 2, "basico")]
    [InlineData(1, 20, 1, "estandar")]
    [InlineData(1, 51, 3, "avanzado")]
    [InlineData(2, 20, 1, "basico")]
    [InlineData(2, 50, 1, "estandar")]
    [InlineData(2, 100, 1, "estandar")]
    [InlineData(2, 101, 1, "avanzado")]
    [InlineData(2, 5, 101, "avanzado")]
    public void El_nivel_depende_de_la_misionalidad_y_manda_el_mayor_entre_vehiculos_y_conductores(int mision, int vehiculos, int conductores, string? esperado) =>
        NivelesPesv.Calcular(mision, vehiculos, conductores).Should().Be(esperado);

    [Fact]
    public void El_catalogo_trae_los_24_pasos_y_los_13_indicadores_en_orden()
    {
        CatalogoPesv.Pasos.Select(p => p.N).Should().Equal(Enumerable.Range(1, 24));
        CatalogoPesv.Indicadores.Select(i => i.N).Should().Equal(Enumerable.Range(1, 13));
        CatalogoPesv.PasoAplica(2, "basico").Should().BeFalse("el comité no es obligatorio en el nivel básico");
        CatalogoPesv.PasoAplica(11, "estandar").Should().BeFalse();
        CatalogoPesv.PasoAplica(11, "avanzado").Should().BeTrue();
        CatalogoPesv.PasoAplica(1, null).Should().BeFalse("sin nivel no hay obligación");
        CatalogoPesv.Porcentaje(1, 3).Should().Be(33.3);
        CatalogoPesv.Porcentaje(1, 0).Should().BeNull();
        CatalogoPesv.TasaSiniestros(1, 2000).Should().Be(2500);
        CatalogoPesv.TasaSiniestros(1, 0).Should().BeNull();
    }

    [Fact]
    public async Task La_configuracion_define_el_nivel_y_sin_ella_cuenta_la_flota()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        await c.PostAsJsonAsync(Flota + "/vehiculos", new { placas = "ABC123, DEF456" }, ct);

        var antes = await Json(await c.GetAsync(Pesv + "/tablero", ct), ct);
        antes.GetProperty("configurado").GetBoolean().Should().BeFalse();
        antes.GetProperty("vehiculos").GetInt32().Should().Be(2);
        antes.GetProperty("nivel").ValueKind.Should().Be(JsonValueKind.Null, "2 vehículos y ningún conductor: no obligado");

        var invalida = await c.PutAsJsonAsync(Pesv + "/config", new { misionalidad = 3, conductores = 1, colaboradores = 1, contratistas = 0, vehiculos = (int?)null, cargoLider = "Jefe" }, ct);
        invalida.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await c.PutAsJsonAsync(Pesv + "/config", new { misionalidad = 1, conductores = 25, colaboradores = 40, contratistas = 3, vehiculos = (int?)null, cargoLider = "Jefe de operaciones" }, ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        var despues = await Json(await c.GetAsync(Pesv + "/tablero", ct), ct);
        despues.GetProperty("configurado").GetBoolean().Should().BeTrue();
        despues.GetProperty("nivel").GetString().Should().Be("estandar");
        despues.GetProperty("cargoLider").GetString().Should().Be("Jefe de operaciones");
        despues.GetProperty("pasos").GetArrayLength().Should().Be(24);
        despues.GetProperty("avance").GetProperty("aplicables").GetInt32().Should().Be(CatalogoPesv.Pasos.Count(p => CatalogoPesv.PasoAplica(p.N, "estandar")));
    }

    [Fact]
    public async Task Guarda_el_avance_de_los_pasos_y_valida_el_estado()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        await c.PutAsJsonAsync(Pesv + "/config", new { misionalidad = 2, conductores = 3, colaboradores = 5, contratistas = 0, vehiculos = 12, cargoLider = (string?)null }, ct);

        (await c.PutAsJsonAsync(Pesv + "/pasos", new { anio = Anio(), paso = 1, estado = "cumplido", evidencia = "Acta de designación", responsable = "Gerente de operaciones", revisado = Enero1() }, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await c.PutAsJsonAsync(Pesv + "/pasos", new { anio = Anio(), paso = 25, estado = "cumplido" }, ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await c.PutAsJsonAsync(Pesv + "/pasos", new { anio = Anio(), paso = 3, estado = "hecho" }, ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await c.PutAsJsonAsync(Pesv + "/pasos", new { anio = 2010, paso = 3, estado = "en_curso" }, ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        await c.PutAsJsonAsync(Pesv + "/pasos", new { anio = Anio(), paso = 3, estado = "en_curso" }, ct);

        var t = await Json(await c.GetAsync($"{Pesv}/tablero?anio={Anio()}", ct), ct);
        t.GetProperty("nivel").GetString().Should().Be("basico");
        var paso1 = t.GetProperty("pasos")[0];
        paso1.GetProperty("estado").GetString().Should().Be("cumplido");
        paso1.GetProperty("evidencia").GetString().Should().Be("Acta de designación");
        t.GetProperty("pasos")[1].GetProperty("aplica").GetBoolean().Should().BeFalse("el comité no aplica al nivel básico");
        t.GetProperty("pasos")[1].GetProperty("estado").GetString().Should().Be("no_aplica");
        t.GetProperty("avance").GetProperty("cumplidos").GetInt32().Should().Be(1);
        t.GetProperty("avance").GetProperty("enCurso").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task Calcula_los_indicadores_de_metas_plan_y_auditoria_con_lo_registrado()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        var anio = Anio();

        var meta1 = await Json(await c.PostAsJsonAsync(Pesv + "/metas", new { anio, descripcion = "Reducir los siniestros 10 %", indicador = 1 }, ct), ct);
        await c.PostAsJsonAsync(Pesv + "/metas", new { anio, descripcion = "Capacitar a todos los conductores", indicador = 12 }, ct);
        await c.PutAsJsonAsync($"{Pesv}/metas/{meta1.GetProperty("id").GetGuid()}", new { alcanzada = true }, ct);
        var formacion = await Json(await c.PostAsJsonAsync(Pesv + "/actividades", new { anio, paso = 10, tipo = "formacion", descripcion = "Curso de manejo defensivo", responsable = "Líder del PESV", programada = Enero1() }, ct), ct);
        await c.PostAsJsonAsync(Pesv + "/actividades", new { anio, paso = 17, tipo = "mantenimiento", descripcion = "Preventivo de la flota", programada = Enero1() }, ct);
        await c.PutAsJsonAsync($"{Pesv}/actividades/{formacion.GetProperty("id").GetGuid()}/ejecutar", new { fecha = Enero1() }, ct);
        var h1 = await Json(await c.PostAsJsonAsync(Pesv + "/hallazgos", new { anio, origen = "auditoria", descripcion = "Faltan registros de inspección", accion = "Crear formato", vence = Enero1() }, ct), ct);
        await c.PostAsJsonAsync(Pesv + "/hallazgos", new { anio, origen = "auditoria", descripcion = "Sin actas del comité" }, ct);
        await c.PostAsJsonAsync(Pesv + "/hallazgos", new { anio, origen = "siniestro", descripcion = "Investigación pendiente" }, ct);
        await c.PutAsJsonAsync($"{Pesv}/hallazgos/{h1.GetProperty("id").GetGuid()}/cerrar", new { fecha = Enero1() }, ct);

        var ind = await Json(await c.GetAsync($"{Pesv}/indicadores?anio={anio}", ct), ct);
        Valor(Indicador(ind, 4), "A").Should().Be(50.0);
        Valor(Indicador(ind, 5), "A").Should().Be(50.0);
        Valor(Indicador(ind, 11), "A").Should().Be(100.0);
        Valor(Indicador(ind, 10), "A").Should().Be(0.0);
        Valor(Indicador(ind, 13), "A").Should().Be(50.0, "solo cuentan los hallazgos de auditoría");

        var tablero = await Json(await c.GetAsync($"{Pesv}/tablero?anio={anio}", ct), ct);
        tablero.GetProperty("atrasadas").GetInt32().Should().Be(1);
        tablero.GetProperty("hallazgosAbiertos").GetInt32().Should().Be(2);
        tablero.GetProperty("hallazgos")[0].GetProperty("cerrado").ValueKind.Should().Be(JsonValueKind.Null, "los abiertos van primero");
    }

    [Fact]
    public async Task Calcula_la_tasa_y_el_costo_de_siniestros_con_el_kilometraje_de_la_flota()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        await c.PostAsJsonAsync(Flota + "/vehiculos", new { placas = "ABC123" }, ct);
        await c.PostAsJsonAsync(Activos + "/lecturas", new { placa = "ABC123", leido = Enero1(), kilometraje = 1000 }, ct);
        await c.PostAsJsonAsync(Activos + "/lecturas", new { placa = "ABC123", leido = Hoy().ToString("yyyy-MM-dd"), kilometraje = 3000 }, ct);
        (await c.PostAsJsonAsync(Activos + "/siniestros", new { placa = "ABC123", ocurrido = Enero1(), tipo = "solo_danos", origen = "empresa", costoDirecto = 800_000m, costoIndirecto = 200_000m }, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        await c.PostAsJsonAsync(Activos + "/siniestros", new { placa = "ABC123", ocurrido = Enero1(), tipo = "hurto", origen = "empresa", costoDirecto = 9_000_000m }, ct);

        var ind = await Json(await c.GetAsync($"{Pesv}/indicadores?anio={Anio()}", ct), ct);

        Valor(Indicador(ind, 1), "A").Should().Be(2500.0, "1 siniestro × 5.000.000 / 2.000 km; el hurto no es siniestro vial");
        Valor(Indicador(ind, 2), "A").Should().Be(1_000_000.0);
    }

    [Fact]
    public async Task Las_mediciones_manuales_solo_valen_para_indicadores_manuales_y_exigen_denominador_en_porcentajes()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        var anio = Anio();

        (await c.PutAsJsonAsync(Pesv + "/mediciones", new { anio, indicador = 1, periodo = "A", numerador = 1m, denominador = (decimal?)null }, ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await c.PutAsJsonAsync(Pesv + "/mediciones", new { anio, indicador = 9, periodo = "Q9", numerador = 1m, denominador = 2m }, ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await c.PutAsJsonAsync(Pesv + "/mediciones", new { anio, indicador = 9, periodo = "M01", numerador = 5m, denominador = (decimal?)null }, ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await c.PutAsJsonAsync(Pesv + "/mediciones", new { anio, indicador = 9, periodo = "M01", numerador = 5m, denominador = 4m }, ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await c.PutAsJsonAsync(Pesv + "/mediciones", new { anio, indicador = 9, periodo = "M01", numerador = 45m, denominador = 60m, nota = "Enero" }, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await c.PutAsJsonAsync(Pesv + "/mediciones", new { anio, indicador = 9, periodo = "M01", numerador = 48m, denominador = 60m }, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await c.PutAsJsonAsync(Pesv + "/mediciones", new { anio, indicador = 3, periodo = "A", numerador = 4m, denominador = (decimal?)null }, ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        var ind = await Json(await c.GetAsync($"{Pesv}/indicadores?anio={anio}", ct), ct);
        var nueve = Indicador(ind, 9).GetProperty("manuales");
        nueve.GetArrayLength().Should().Be(1, "la misma medición se reemplaza");
        nueve[0].GetProperty("valor").GetDouble().Should().Be(80.0);
        Indicador(ind, 3).GetProperty("manuales")[0].GetProperty("valor").GetDouble().Should().Be(4.0);
    }

    [Fact]
    public async Task Valida_metas_actividades_y_hallazgos_y_permite_quitarlos()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        var anio = Anio();

        (await c.PostAsJsonAsync(Pesv + "/metas", new { anio, descripcion = "ab" }, ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await c.PostAsJsonAsync(Pesv + "/metas", new { anio, descripcion = "Meta válida", indicador = 14 }, ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await c.PostAsJsonAsync(Pesv + "/actividades", new { anio, tipo = "otro", descripcion = "Actividad válida", programada = Enero1() }, ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await c.PostAsJsonAsync(Pesv + "/actividades", new { anio, tipo = "general", descripcion = "Actividad de otro año", programada = new DateOnly(anio - 1, 6, 1).ToString("yyyy-MM-dd") }, ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await c.PostAsJsonAsync(Pesv + "/hallazgos", new { anio, origen = "rumor", descripcion = "Hallazgo válido" }, ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var a = await Json(await c.PostAsJsonAsync(Pesv + "/actividades", new { anio, tipo = "simulacro", descripcion = "Simulacro de emergencia vial", programada = Enero1() }, ct), ct);
        var futuro = await c.PutAsJsonAsync($"{Pesv}/actividades/{a.GetProperty("id").GetGuid()}/ejecutar", new { fecha = Hoy().AddDays(3).ToString("yyyy-MM-dd") }, ct);
        futuro.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        (await c.DeleteAsync($"{Pesv}/actividad/{a.GetProperty("id").GetGuid()}", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await c.DeleteAsync($"{Pesv}/actividad/{a.GetProperty("id").GetGuid()}", ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await c.DeleteAsync($"{Pesv}/vehiculo/{Guid.NewGuid()}", ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Json(await c.GetAsync($"{Pesv}/tablero?anio={anio}", ct), ct)).GetProperty("actividades").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Agrupa_las_infracciones_del_anio_por_codigo_y_cuenta_las_que_tienen_conductor()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), [.. Todo, Permisos.ConductoresGestionar]));
        await c.PostAsJsonAsync(Flota + "/vehiculos", new { placas = "ABC123" }, ct);
        await c.PostAsJsonAsync(Program.Prefijo + "/conductores/carga", new { asignaciones = new[] { new { placa = "ABC123", conductor = "C-01", desde = Enero1(), hasta = (string?)null } }, licencias = Array.Empty<object>() }, ct);
        api.Comparendos.Agregar("K-1", "ABC123", Hoy(), 500_000m, "Pendiente", "C14");
        api.Comparendos.Agregar("K-2", "ABC123", Hoy(), 300_000m, "Pagado", "C14");
        api.Comparendos.Agregar("K-3", "ABC123", Hoy(), 100_000m, "Pendiente", "C02");
        api.Comparendos.Agregar("K-4", "ABC123", new DateOnly(Anio() - 1, 6, 1), 100_000m, "Pagado", "C02");

        var filas = await Json(await c.GetAsync($"{Pesv}/infracciones?anio={Anio()}", ct), ct);

        filas.GetArrayLength().Should().Be(2);
        filas[0].GetProperty("codigo").GetString().Should().Be("C14");
        filas[0].GetProperty("n").GetInt32().Should().Be(2);
        filas[0].GetProperty("valor").GetDecimal().Should().Be(800_000m);
        filas[0].GetProperty("conConductor").GetInt32().Should().Be(2);
    }

    [Fact]
    public async Task Pide_el_permiso_del_pesv_y_aisla_a_cada_empresa()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var a = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        using var b = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        using var soloVer = api.Cliente(api.Token(Guid.NewGuid(), [Permisos.PesvVer]));
        using var sinPermiso = api.Cliente(api.Token(Guid.NewGuid(), [Permisos.FlotaVer]));
        await a.PutAsJsonAsync(Pesv + "/config", new { misionalidad = 1, conductores = 30, colaboradores = 0, contratistas = 0, vehiculos = 30, cargoLider = "Jefe" }, ct);
        var meta = await Json(await a.PostAsJsonAsync(Pesv + "/metas", new { anio = Anio(), descripcion = "Meta de la empresa A" }, ct), ct);

        (await soloVer.GetAsync(Pesv + "/tablero", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await soloVer.PostAsJsonAsync(Pesv + "/metas", new { anio = Anio(), descripcion = "No debería" }, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await soloVer.PutAsJsonAsync(Pesv + "/config", new { misionalidad = 1, conductores = 1, colaboradores = 0, contratistas = 0, vehiculos = 1 }, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await sinPermiso.GetAsync(Pesv + "/indicadores", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var deB = await Json(await b.GetAsync(Pesv + "/tablero", ct), ct);
        deB.GetProperty("configurado").GetBoolean().Should().BeFalse();
        deB.GetProperty("metas").GetArrayLength().Should().Be(0);
        (await b.DeleteAsync($"{Pesv}/meta/{meta.GetProperty("id").GetGuid()}", ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await b.PutAsJsonAsync($"{Pesv}/metas/{meta.GetProperty("id").GetGuid()}", new { alcanzada = true }, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
