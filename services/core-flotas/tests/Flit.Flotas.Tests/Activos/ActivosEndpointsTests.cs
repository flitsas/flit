using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Flotas.Api;
using Flit.Flotas.Api.Plataforma;
using Flit.Flotas.Tests.Apoyo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Flotas.Tests.Activos;

/// <summary>
/// Activos y hoja de vida (F2, ADR-0102) de punta a punta contra la API de verdad y una base efímera: riesgo, ficha, conciliación,
/// cargas, siniestros, mantenimientos, odómetro, permisos y aislamiento entre empresas.
/// </summary>
public sealed class ActivosEndpointsTests
{
    private const string Flota = Program.Prefijo + "/flota";
    private const string Activos = Program.Prefijo + "/activos";
    private static readonly string[] Ver = [Permisos.ActivosVer];
    private static readonly string[] Todo = [Permisos.FlotaVer, Permisos.FlotaGestionar, Permisos.ActivosVer, Permisos.ActivosGestionar];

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

    private static string Dia(int desdeHoy) => Flit.Flotas.Api.Modulos.Flota.FlotaEndpoints.Hoy(TimeProvider.System).AddDays(desdeHoy).ToString("yyyy-MM-dd");

    private static Task<HttpResponseMessage> Alta(HttpClient c, string placas, CancellationToken ct) => c.PostAsJsonAsync(Flota + "/vehiculos", new { placas }, ct);

    [Fact]
    public async Task El_listado_calcula_el_riesgo_por_documentos_y_filtra()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        await c.PostAsJsonAsync(Flota + "/vencimientos", new
        {
            agregar = true,
            filas = new[]
            {
                new { placa = "VEN111", soat = Dia(-5), rtm = Dia(200) },
                new { placa = "POR222", soat = Dia(10), rtm = Dia(200) },
                new { placa = "VIG333", soat = Dia(100), rtm = Dia(200) },
            },
        }, ct);

        async Task<string[]> Placas(string q) => (await Json(await c.GetAsync(Activos + "/vehiculos" + q, ct), ct)).GetProperty("filas").EnumerateArray().Select(f => f.GetProperty("placa").GetString()!).ToArray();

        (await Placas(string.Empty)).Should().Equal("VEN111", "POR222", "VIG333");
        (await Placas("?nivel=alto")).Should().Equal("VEN111");
        (await Placas("?nivel=medio")).Should().Equal("POR222");
        (await Placas("?motivo=documentos_vencidos")).Should().Equal("VEN111");
        (await c.GetAsync(Activos + "/vehiculos?nivel=raro", ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var resumen = await Json(await c.GetAsync(Activos + "/resumen", ct), ct);
        resumen.GetProperty("alto").GetInt32().Should().Be(1);
        resumen.GetProperty("medio").GetInt32().Should().Be(1);
        resumen.GetProperty("bajo").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task Conciliar_a_vendido_saca_al_vehiculo_del_riesgo_de_documentos()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        await c.PostAsJsonAsync(Flota + "/vencimientos", new { agregar = true, filas = new[] { new { placa = "VEN111", soat = Dia(-5), rtm = (string?)null } } }, ct);

        var respuesta = await c.PutAsJsonAsync(Activos + "/vehiculos/VEN111/estado", new { estado = "vendido", nota = "Venta a tercero", desde = Dia(-2) }, ct);
        var invalido = await c.PutAsJsonAsync(Activos + "/vehiculos/VEN111/estado", new { estado = "regalado" }, ct);

        respuesta.StatusCode.Should().Be(HttpStatusCode.OK);
        invalido.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var ficha = await Json(await c.GetAsync(Activos + "/vehiculos/VEN111", ct), ct);
        ficha.GetProperty("estado").GetProperty("clave").GetString().Should().Be("vendido");
        ficha.GetProperty("riesgo").GetProperty("nivel").GetString().Should().Be("bajo");
    }

    [Fact]
    public async Task Datos_del_activo_se_editan_y_se_cargan_por_archivo()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        var empresa = Guid.NewGuid();
        using var c = api.Cliente(api.Token(empresa, Todo));
        await Alta(c, "ABC123 DEF456", ct);

        var carga = await Json(await c.PostAsJsonAsync(Activos + "/datos", new
        {
            filas = new object[]
            {
                new { placa = "abc-123", marca = "Renault", linea = "Duster", vin = "9FB4SRC15KM123456", entregado = "2024-05-01", valor = 85000000m, kilometraje = 12000 },
                new { placa = "ZZZ999", marca = "Kia", linea = (string?)null, vin = (string?)null, entregado = (string?)null, valor = (decimal?)null, kilometraje = (int?)null },
            },
        }, ct), ct);
        var vinMalo = await c.PutAsJsonAsync(Activos + "/vehiculos/DEF456", new { marca = "Mazda", vin = "12345" }, ct);
        var edita = await c.PutAsJsonAsync(Activos + "/vehiculos/ABC123", new { marca = "Renault", linea = (string?)null, vin = "9FB4SRC15KM123456", valor = 90000000m }, ct);

        carga.GetProperty("actualizados").GetInt32().Should().Be(1);
        carga.GetProperty("fueraDeFlota").GetInt32().Should().Be(1);
        vinMalo.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        edita.StatusCode.Should().Be(HttpStatusCode.OK);
        var ficha = await Json(await c.GetAsync(Activos + "/vehiculos/ABC123", ct), ct);
        ficha.GetProperty("marca").GetString().Should().Be("Renault");
        ficha.GetProperty("linea").ValueKind.Should().Be(JsonValueKind.Null, "al editar, un campo vacío sí borra");
        ficha.GetProperty("valor").GetDecimal().Should().Be(90000000m);
        ficha.GetProperty("kilometraje").GetInt32().Should().Be(12000);
    }

    [Fact]
    public async Task Un_siniestro_grave_sube_el_riesgo_y_se_valida_por_tipo()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        await Alta(c, "ABC123", ct);

        var sinMuertos = await c.PostAsJsonAsync(Activos + "/siniestros", new { placa = "ABC123", ocurrido = Dia(-10), tipo = "fatalidad", origen = "empresa" }, ct);
        var futuro = await c.PostAsJsonAsync(Activos + "/siniestros", new { placa = "ABC123", ocurrido = Dia(3), tipo = "solo_danos", origen = "empresa" }, ct);
        var cedula = await c.PostAsJsonAsync(Activos + "/siniestros", new { placa = "ABC123", ocurrido = Dia(-10), tipo = "solo_danos", origen = "empresa", conductor = "1032456789" }, ct);
        var grave = await c.PostAsJsonAsync(Activos + "/siniestros", new { placa = "ABC123", ocurrido = Dia(-10), tipo = "fatalidad", fallecidos = 1, origen = "aseguradora", conductor = "COND-07", costoDirecto = 5000000m }, ct);

        sinMuertos.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Json(sinMuertos, ct)).GetProperty("campo").GetString().Should().Be("fallecidos");
        futuro.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        cedula.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, "un código que parece documento no se guarda");
        grave.StatusCode.Should().Be(HttpStatusCode.OK);
        var listado = await Json(await c.GetAsync(Activos + "/vehiculos", ct), ct);
        listado.GetProperty("filas")[0].GetProperty("nivel").GetString().Should().Be("alto");
        var lista = await Json(await c.GetAsync(Activos + "/siniestros", ct), ct);
        lista.GetProperty("ultimoAnio").GetProperty("fallecidos").GetInt32().Should().Be(1);
        lista.GetProperty("ultimoAnio").GetProperty("graves").GetInt32().Should().Be(1);
        var id = lista.GetProperty("filas")[0].GetProperty("id").GetGuid();
        (await c.DeleteAsync($"{Activos}/siniestros/{id}", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Json(await c.GetAsync(Activos + "/siniestros", ct), ct)).GetProperty("total").GetInt32().Should().Be(0);
    }

    [Fact]
    public async Task Carga_de_siniestros_no_repite_y_avisa_de_las_placas_fuera_de_la_flota()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        await Alta(c, "ABC123", ct);
        var cuerpo = new
        {
            origen = "aseguradora",
            filas = new object[]
            {
                new { placa = "ABC123", ocurrido = Dia(-20), tipo = "solo_danos", reclamo = "en_tramite" },
                new { placa = "ABC123", ocurrido = Dia(-20), tipo = "solo_danos", reclamo = "en_tramite" },
                new { placa = "QWE456", ocurrido = Dia(-20), tipo = "hurto", reclamo = "sin_reclamo" },
            },
        };

        var primera = await Json(await c.PostAsJsonAsync(Activos + "/siniestros/carga", cuerpo, ct), ct);
        var segunda = await Json(await c.PostAsJsonAsync(Activos + "/siniestros/carga", cuerpo, ct), ct);

        primera.GetProperty("nuevos").GetInt32().Should().Be(1);
        primera.GetProperty("fueraDeFlota").GetInt32().Should().Be(1);
        primera.GetProperty("yaEstaban").GetInt32().Should().Be(1, "la fila repetida dentro del mismo archivo");
        segunda.GetProperty("nuevos").GetInt32().Should().Be(0);
    }

    [Fact]
    public async Task Mantenimientos_alimentan_el_odometro_y_este_no_retrocede()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        var empresa = Guid.NewGuid();
        using var c = api.Cliente(api.Token(empresa, Todo));
        await Alta(c, "ABC123", ct);

        var primero = await c.PostAsJsonAsync(Activos + "/mantenimientos", new { placa = "ABC123", fecha = Dia(-60), tipo = "preventivo", kilometraje = 10000, descripcion = "Cambio de aceite", taller = "Taller Uno", costo = 250000m }, ct);
        var repetido = await c.PostAsJsonAsync(Activos + "/mantenimientos", new { placa = "ABC123", fecha = Dia(-60), tipo = "preventivo", kilometraje = 10000, descripcion = "Cambio de aceite" }, ct);
        var retrocede = await c.PostAsJsonAsync(Activos + "/lecturas", new { placa = "ABC123", leido = Dia(-30), kilometraje = 9000 }, ct);
        var avanza = await c.PostAsJsonAsync(Activos + "/lecturas", new { placa = "ABC123", leido = Dia(-30), kilometraje = 11000 }, ct);
        var adelantada = await c.PostAsJsonAsync(Activos + "/lecturas", new { placa = "ABC123", leido = Dia(-45), kilometraje = 12000 }, ct);

        primero.StatusCode.Should().Be(HttpStatusCode.OK);
        repetido.StatusCode.Should().Be(HttpStatusCode.Conflict);
        retrocede.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Json(retrocede, ct)).GetProperty("code").GetString().Should().Be("ODOMETRO_INCOHERENTE");
        avanza.StatusCode.Should().Be(HttpStatusCode.OK);
        adelantada.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, "una lectura posterior marca menos");
        var ficha = await Json(await c.GetAsync(Activos + "/vehiculos/ABC123", ct), ct);
        ficha.GetProperty("kilometraje").GetInt32().Should().Be(11000);
        ficha.GetProperty("mantenimientos").GetArrayLength().Should().Be(1);
        ficha.GetProperty("lecturas").GetArrayLength().Should().Be(2);
        var lista = await Json(await c.GetAsync(Activos + "/mantenimientos?q=aceite", ct), ct);
        lista.GetProperty("total").GetInt32().Should().Be(1);
        lista.GetProperty("ultimoAnio").GetProperty("preventivos").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task Carga_de_mantenimientos_no_duplica_y_registra_el_kilometraje()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        await Alta(c, "ABC123", ct);
        var cuerpo = new
        {
            filas = new object[]
            {
                new { placa = "ABC123", fecha = Dia(-40), tipo = "correctivo", kilometraje = 5000, descripcion = "Frenos", taller = "T1", costo = 100000m },
                new { placa = "ABC123", fecha = Dia(-20), tipo = "preventivo", kilometraje = 6000, descripcion = (string?)null, taller = (string?)null, costo = (decimal?)null },
                new { placa = "ZZZ999", fecha = Dia(-20), tipo = "preventivo", kilometraje = 1, descripcion = (string?)null, taller = (string?)null, costo = (decimal?)null },
            },
        };

        var primera = await Json(await c.PostAsJsonAsync(Activos + "/mantenimientos/carga", cuerpo, ct), ct);
        var segunda = await Json(await c.PostAsJsonAsync(Activos + "/mantenimientos/carga", cuerpo, ct), ct);

        primera.GetProperty("nuevos").GetInt32().Should().Be(2);
        primera.GetProperty("fueraDeFlota").GetInt32().Should().Be(1);
        segunda.GetProperty("nuevos").GetInt32().Should().Be(0);
        (await Json(await c.GetAsync(Activos + "/vehiculos/ABC123", ct), ct)).GetProperty("kilometraje").GetInt32().Should().Be(6000);
    }

    [Fact]
    public async Task Una_empresa_no_ve_ni_toca_los_activos_de_otra()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var a = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        using var b = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        await Alta(a, "ABC123", ct);
        await a.PostAsJsonAsync(Activos + "/siniestros", new { placa = "ABC123", ocurrido = Dia(-10), tipo = "solo_danos", origen = "empresa" }, ct);
        var idDeA = (await Json(await a.GetAsync(Activos + "/siniestros", ct), ct)).GetProperty("filas")[0].GetProperty("id").GetGuid();

        (await b.GetAsync(Activos + "/vehiculos/ABC123", ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await b.PutAsJsonAsync(Activos + "/vehiculos/ABC123/estado", new { estado = "baja" }, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await b.PostAsJsonAsync(Activos + "/siniestros", new { placa = "ABC123", ocurrido = Dia(-10), tipo = "solo_danos", origen = "empresa" }, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await b.DeleteAsync($"{Activos}/siniestros/{idDeA}", ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Json(await b.GetAsync(Activos + "/siniestros", ct), ct)).GetProperty("total").GetInt32().Should().Be(0);
        (await Json(await a.GetAsync(Activos + "/siniestros", ct), ct)).GetProperty("total").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task Permisos_de_activos()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        var empresa = Guid.NewGuid();
        using var gestor = api.Cliente(api.Token(empresa, Todo));
        await Alta(gestor, "ABC123", ct);
        using var soloVer = api.Cliente(api.Token(empresa, Ver));
        using var soloFlota = api.Cliente(api.Token(empresa, [Permisos.FlotaVer, Permisos.FlotaGestionar]));

        (await soloVer.GetAsync(Activos + "/resumen", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await soloVer.GetAsync(Activos + "/vehiculos/ABC123", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await soloVer.PutAsJsonAsync(Activos + "/vehiculos/ABC123/estado", new { estado = "baja" }, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await soloVer.PostAsJsonAsync(Activos + "/lecturas", new { placa = "ABC123", leido = Dia(-1), kilometraje = 1 }, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await soloFlota.GetAsync(Activos + "/resumen", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden, "tener Flota no da Activos");
    }
}
