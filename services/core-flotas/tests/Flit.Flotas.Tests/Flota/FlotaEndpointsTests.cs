using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Flotas.Api;
using Flit.Flotas.Api.Plataforma;
using Flit.Flotas.Tests.Apoyo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Flotas.Tests.Flota;

/// <summary>
/// Módulo Flota (F1, ADR-0102) de punta a punta contra la API de verdad y una base efímera: alta de placas, listado con filtros por
/// documentos, resumen, carga y edición de vencimientos, baja, permisos, suscripción y aislamiento entre empresas.
/// </summary>
public sealed class FlotaEndpointsTests
{
    private const string Base = Program.Prefijo + "/flota";
    private static readonly string[] Ver = [Permisos.FlotaVer];
    private static readonly string[] Gestionar = [Permisos.FlotaVer, Permisos.FlotaGestionar];

    private sealed record Fila(string Placa, string? Soat, string? Rtm);

    private static async Task<JsonElement> Json(HttpResponseMessage r, CancellationToken ct) => await r.Content.ReadFromJsonAsync<JsonElement>(ct);

    private static async Task<ApiDePrueba?> ApiAsync()
    {
        var api = await ApiDePrueba.ConBaseAsync();
        if (api.Omitir is not null)
        {
            await api.DisposeAsync();
            Assert.Skip(api.Omitir);
        }

        return api;
    }

    [Fact]
    public async Task Agregar_placas_las_lee_sin_repetir_y_avisa_de_los_descartes()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = (await ApiAsync())!;
        var empresa = Guid.NewGuid();
        using var cliente = api.Cliente(api.Token(empresa, Gestionar));

        var primera = await cliente.PostAsJsonAsync(Base + "/vehiculos", new { placas = "abc-123, DEF456 hola ABC123" }, ct);
        var segunda = await cliente.PostAsJsonAsync(Base + "/vehiculos", new { placas = "ABC123 GHI789" }, ct);

        primera.StatusCode.Should().Be(HttpStatusCode.OK);
        var a = await Json(primera, ct);
        a.GetProperty("recibidas").GetInt32().Should().Be(2);
        a.GetProperty("nuevas").GetInt32().Should().Be(2);
        a.GetProperty("repetidas").GetInt32().Should().Be(1);
        a.GetProperty("descartes").EnumerateArray().Select(x => x.GetString()).Should().Equal("HOLA");
        (await Json(segunda, ct)).GetProperty("nuevas").GetInt32().Should().Be(1, "ABC123 ya estaba en la flota");

        await using var db = api.Contexto(empresa);
        (await db.Vehiculos.Select(v => v.Placa).OrderBy(p => p).ToListAsync(ct)).Should().Equal("ABC123", "DEF456", "GHI789");
        (await db.Auditoria.Select(x => x.Accion).ToListAsync(ct)).Should().Equal("flota.agregada", "flota.agregada");
    }

    [Fact]
    public async Task Texto_sin_placas_responde_422()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = (await ApiAsync())!;
        using var cliente = api.Cliente(api.Token(permisos: Gestionar));

        var respuesta = await cliente.PostAsJsonAsync(Base + "/vehiculos", new { placas = "nada que ver aquí" }, ct);

        respuesta.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Json(respuesta, ct)).GetProperty("code").GetString().Should().Be("SIN_PLACAS");
    }

    [Fact]
    public async Task Cargar_vencimientos_agrega_y_una_fecha_vacia_no_borra_la_anterior()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = (await ApiAsync())!;
        var empresa = Guid.NewGuid();
        using var cliente = api.Cliente(api.Token(empresa, Gestionar));
        await cliente.PostAsJsonAsync(Base + "/vehiculos", new { placas = "ABC123" }, ct);

        var primera = await cliente.PostAsJsonAsync(Base + "/vencimientos", new
        {
            agregar = true,
            filas = new[] { new Fila("abc-123", "2027-03-01", "2027-04-01"), new Fila("XYZ987", "2027-05-01", null) },
        }, ct);
        var segunda = await cliente.PostAsJsonAsync(Base + "/vencimientos", new
        {
            agregar = false,
            filas = new[] { new Fila("ABC123", null, "2027-09-09"), new Fila("QWE111", "2027-01-01", null) },
        }, ct);

        var r1 = await Json(primera, ct);
        r1.GetProperty("actualizados").GetInt32().Should().Be(2);
        r1.GetProperty("agregados").GetInt32().Should().Be(1);
        var r2 = await Json(segunda, ct);
        r2.GetProperty("actualizados").GetInt32().Should().Be(1);
        r2.GetProperty("fuera").GetInt32().Should().Be(1, "QWE111 no está en la flota y no se pidió agregarla");
        await using var db = api.Contexto(empresa);
        var abc = await db.Vehiculos.SingleAsync(v => v.Placa == "ABC123", ct);
        abc.SoatVence.Should().Be(new DateOnly(2027, 3, 1), "una fecha vacía no borra la que ya estaba");
        abc.RtmVence.Should().Be(new DateOnly(2027, 9, 9));
        abc.DocumentosOrigen.Should().Be("empresa");
    }

    [Fact]
    public async Task Editar_vencimientos_si_borra_con_fecha_vacia_y_rechaza_fechas_fuera_de_rango()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = (await ApiAsync())!;
        var empresa = Guid.NewGuid();
        using var cliente = api.Cliente(api.Token(empresa, Gestionar));
        await cliente.PostAsJsonAsync(Base + "/vencimientos", new { agregar = true, filas = new[] { new Fila("ABC123", "2027-03-01", "2027-04-01") } }, ct);
        Guid id;
        await using (var db = api.Contexto(empresa))
            id = (await db.Vehiculos.SingleAsync(ct)).Id;

        var borra = await cliente.PutAsJsonAsync($"{Base}/vehiculos/{id}/vencimientos", new { soat = (string?)null, rtm = "2027-12-12" }, ct);
        var fuera = await cliente.PutAsJsonAsync($"{Base}/vehiculos/{id}/vencimientos", new { soat = "2150-01-01", rtm = (string?)null }, ct);

        borra.StatusCode.Should().Be(HttpStatusCode.OK);
        fuera.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Json(fuera, ct)).GetProperty("code").GetString().Should().Be("FECHA_INVALIDA");
        await using var lectura = api.Contexto(empresa);
        var v = await lectura.Vehiculos.SingleAsync(ct);
        v.SoatVence.Should().BeNull("al editar, una fecha vacía sí borra");
        v.RtmVence.Should().Be(new DateOnly(2027, 12, 12));
    }

    [Fact]
    public async Task Listado_y_resumen_filtran_por_documentos_y_placa()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = (await ApiAsync())!;
        var empresa = Guid.NewGuid();
        using var cliente = api.Cliente(api.Token(empresa, Gestionar));
        var hoy = Flit.Flotas.Api.Modulos.Flota.FlotaEndpoints.Hoy(TimeProvider.System);
        string D(int dias) => hoy.AddDays(dias).ToString("yyyy-MM-dd");
        await cliente.PostAsJsonAsync(Base + "/vencimientos", new
        {
            agregar = true,
            filas = new[]
            {
                new Fila("VEN111", D(-5), D(200)),   // vencido
                new Fila("POR222", D(10), D(200)),   // por vencer
                new Fila("VIG333", D(100), D(200)),  // vigente
                new Fila("MIX444", D(-1), D(5)),     // vencido (gana sobre por vencer)
            },
        }, ct);
        await cliente.PostAsJsonAsync(Base + "/vehiculos", new { placas = "SIN555" }, ct);

        async Task<string[]> Placas(string consulta) =>
            (await Json(await cliente.GetAsync(Base + "/vehiculos" + consulta, ct), ct)).GetProperty("filas").EnumerateArray()
            .Select(f => f.GetProperty("placa").GetString()!).ToArray();

        (await Placas("?doc=vencidos")).Should().Equal("MIX444", "VEN111");
        (await Placas("?doc=por_vencer")).Should().Equal("POR222");
        (await Placas("?doc=sin_dato")).Should().Equal("SIN555");
        (await Placas("?q=in-5")).Should().Equal("SIN555");
        (await Placas(string.Empty)).Should().HaveCount(5);
        (await cliente.GetAsync(Base + "/vehiculos?doc=raro", ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var resumen = await Json(await cliente.GetAsync(Base + "/resumen", ct), ct);
        resumen.GetProperty("vehiculos").GetInt32().Should().Be(5);
        resumen.GetProperty("vencidos").GetInt32().Should().Be(2);
        resumen.GetProperty("porVencer").GetInt32().Should().Be(1);
        resumen.GetProperty("sinDato").GetInt32().Should().Be(1);
        resumen.GetProperty("conSoat").GetInt32().Should().Be(4);
        var fila = (await Json(await cliente.GetAsync(Base + "/vehiculos?q=POR222", ct), ct)).GetProperty("filas")[0];
        fila.GetProperty("soat").GetProperty("clave").GetString().Should().Be("por_vencer");
        fila.GetProperty("soat").GetProperty("dias").GetInt32().Should().Be(10);
    }

    [Fact]
    public async Task Quitar_borra_el_vehiculo_y_deja_rastro()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = (await ApiAsync())!;
        var empresa = Guid.NewGuid();
        using var cliente = api.Cliente(api.Token(empresa, Gestionar));
        await cliente.PostAsJsonAsync(Base + "/vehiculos", new { placas = "ABC123" }, ct);
        Guid id;
        await using (var db = api.Contexto(empresa))
            id = (await db.Vehiculos.SingleAsync(ct)).Id;

        var respuesta = await cliente.DeleteAsync($"{Base}/vehiculos/{id}", ct);
        var otraVez = await cliente.DeleteAsync($"{Base}/vehiculos/{id}", ct);

        respuesta.StatusCode.Should().Be(HttpStatusCode.OK);
        otraVez.StatusCode.Should().Be(HttpStatusCode.NotFound);
        await using var lectura = api.Contexto(empresa);
        (await lectura.Vehiculos.CountAsync(ct)).Should().Be(0);
        (await lectura.Auditoria.Select(x => x.Accion).ToListAsync(ct)).Should().Contain("flota.quitada");
    }

    [Fact]
    public async Task Una_empresa_no_ve_ni_toca_la_flota_de_otra()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = (await ApiAsync())!;
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        using var deA = api.Cliente(api.Token(a, Gestionar));
        using var deB = api.Cliente(api.Token(b, Gestionar));
        await deA.PostAsJsonAsync(Base + "/vehiculos", new { placas = "ABC123" }, ct);
        await deB.PostAsJsonAsync(Base + "/vehiculos", new { placas = "ABC123 ZZZ999" }, ct);
        Guid idDeA;
        await using (var db = api.Contexto(a))
            idDeA = (await db.Vehiculos.SingleAsync(ct)).Id;

        var listadoB = await Json(await deB.GetAsync(Base + "/vehiculos", ct), ct);
        var quitarAjeno = await deB.DeleteAsync($"{Base}/vehiculos/{idDeA}", ct);
        var editarAjeno = await deB.PutAsJsonAsync($"{Base}/vehiculos/{idDeA}/vencimientos", new { soat = "2027-01-01", rtm = (string?)null }, ct);

        listadoB.GetProperty("total").GetInt32().Should().Be(2, "B tiene la misma placa que A, pero es otra fila");
        quitarAjeno.StatusCode.Should().Be(HttpStatusCode.NotFound);
        editarAjeno.StatusCode.Should().Be(HttpStatusCode.NotFound);
        await using var lecturaA = api.Contexto(a);
        (await lecturaA.Vehiculos.CountAsync(ct)).Should().Be(1, "la flota de A sigue intacta");
        await using var sinEmpresa = api.Contexto(null);
        (await sinEmpresa.Vehiculos.CountAsync(ct)).Should().Be(0, "sin empresa en el token no se ve nada");
    }

    [Fact]
    public async Task Permisos_y_suscripcion()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = (await ApiAsync())!;
        var empresa = Guid.NewGuid();
        using var soloVer = api.Cliente(api.Token(empresa, Ver));
        using var sinPermisos = api.Cliente(api.Token(empresa, []));
        using var otraAudiencia = api.Cliente(api.Token(empresa, Gestionar, audiencia: "diagnostico"));

        (await soloVer.GetAsync(Base + "/resumen", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await soloVer.PostAsJsonAsync(Base + "/vehiculos", new { placas = "ABC123" }, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden, "ver no es gestionar");
        (await soloVer.DeleteAsync($"{Base}/vehiculos/{Guid.NewGuid()}", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await sinPermisos.GetAsync(Base + "/resumen", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await sinPermisos.GetAsync(Program.Prefijo + "/sesion", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden, "sin permisos de Flotas no abre sesión");
        (await otraAudiencia.GetAsync(Base + "/resumen", ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await api.Anonimo().GetAsync(Base + "/resumen", ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        api.Productos.Apagar(empresa);
        var suspendido = await soloVer.GetAsync(Base + "/resumen", ct);
        suspendido.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Json(suspendido, ct)).GetProperty("code").GetString().Should().Be("PRODUCTO_NO_HABILITADO");
    }

    [Fact]
    public async Task La_sesion_trae_los_permisos_del_producto()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = (await ApiAsync())!;
        using var cliente = api.Cliente(api.Token(permisos: [Permisos.FlotaVer, "tramites.leer"]));

        var sesion = await Json(await cliente.GetAsync(Program.Prefijo + "/sesion", ct), ct);

        sesion.GetProperty("permisos").EnumerateArray().Select(p => p.GetString()).Should().Equal(Permisos.FlotaVer);
        sesion.GetProperty("esSuperAdmin").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public void El_manifiesto_declara_los_roles_y_permisos_del_producto()
    {
        var cuerpo = JsonSerializer.SerializeToElement(RegistroManifiesto.Cuerpo());

        cuerpo.GetProperty("modules").EnumerateArray().SelectMany(m => m.GetProperty("permissions").EnumerateArray())
            .Select(p => p.GetProperty("slug").GetString()).Should().BeEquivalentTo(Permisos.Todos);
        cuerpo.GetProperty("defaultRoles").EnumerateArray().Select(r => r.GetProperty("code").GetString())
            .Should().Equal("usuario_flotas", "admin_flotas");
    }
}
