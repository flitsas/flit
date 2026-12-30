using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Admin.Domain.Plataforma.Soat;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;
using static Flit.Admin.Tests.Plataforma.MontosAnualesTestSupport;

namespace Flit.Admin.Tests.Plataforma;

/// <summary>
/// HU #15298 — Super Admin mantiene tramos de cilindraje y primas SOAT por clase, tramo y año. Uso de ejemplo:
/// <c>POST /api/v1/admin/plataforma/soat-displacement-bands { "code": "T1", "name": "Tramo 1", "minCc": 0, "maxCc": 1 }</c>.
/// Los tramos son globales y no se pueden traslapar: esta clase usa solo cilindrajes desde 90 000 y exige que ningún
/// tramo activo ajeno llegue hasta ahí. No la corras contra la base del E2E.
/// </summary>
public sealed class SoatTariffTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    /// <summary>Año reservado de esta clase. 2089 no lo crea nadie.</summary>
    private const short Anio = 2090;
    private const short AnioSinCabecera = 2089;
    private const long Maximo = 999_999_999_999;
    private const string Tramos = "/api/v1/admin/plataforma/soat-displacement-bands";
    private const string TablaTramos = "catalogs.soat_displacement_bands";
    private const string Tabla = "admin.soat_renewal_tariffs";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ── AC1 ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC1_SuperAdminRegistraTramosFijos_YSePersisten()
    {
        await using var e = await Escenario.CrearAsync(factory);
        using var client = ClienteAdmin(factory);

        var alta = await client.PostAsJsonAsync(Tramos, new { code = e.Codigo("B"), name = "  Alto  ", minCc = 90_101, maxCc = (int?)null }, Ct);
        var abierto = await OkAsync(alta, Ct, HttpStatusCode.Created);
        var id = abierto.GetProperty("id").GetGuid();
        alta.Headers.Location!.ToString().Should().Be($"{Tramos}/{id}");
        abierto.GetProperty("name").GetString().Should().Be("Alto");
        abierto.GetProperty("maxCc").ValueKind.Should().Be(JsonValueKind.Null, "sin tope");
        abierto.GetProperty("isActive").GetBoolean().Should().BeTrue();
        abierto.GetProperty("hasTariffs").GetBoolean().Should().BeFalse();
        abierto.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(
            "id", "code", "name", "minCc", "maxCc", "isActive", "rowVersion", "updatedAt", "hasTariffs");
        (await e.Sql.EscalarAsync<DateTime>($"SELECT created_at FROM {TablaTramos} WHERE id = '{id}'", Ct))
            .Should().Be(Fecha(abierto), "la creación también es un cambio");
        await TramoAsync(client, e, "A", 90_000, 90_100);

        var lista = (await OkAsync(await client.GetAsync(Tramos, Ct), Ct)).GetProperty("items").EnumerateArray()
            .Where(t => e.EsPropio(t)).ToList();
        lista.Select(t => t.GetProperty("code").GetString()).Should().Equal(e.Codigo("A"), e.Codigo("B"));
        lista.Single(t => Id(t) == id).GetRawText().Should().Be(abierto.GetRawText(), "el alta y la lectura dicen lo mismo");
        (await e.Sql.EscalarAsync<int>($"SELECT min_cc FROM {TablaTramos} WHERE id = '{id}'", Ct)).Should().Be(90_101);

        var editado = await OkAsync(await EditarAsync(client, abierto, name: "Otro", maxCc: 99_999, isActive: false), Ct);
        editado.GetProperty("name").GetString().Should().Be("Otro");
        editado.GetProperty("maxCc").GetInt32().Should().Be(99_999);
        editado.GetProperty("isActive").GetBoolean().Should().BeFalse();
        editado.GetProperty("rowVersion").GetInt64().Should().Be(1, "la versión posterior al trigger");
        Fecha(editado).Should().BeAfter(Fecha(abierto));
        await OkAsync(await EditarAsync(client, editado, isActive: true), Ct);
    }

    [Fact]
    public async Task AC1_AnioNuevoNaceVacio_YSuperAdminCargaPorClaseTramoYAnio()
    {
        await using var e = await Escenario.CrearAsync(factory);
        using var client = ClienteAdmin(factory);
        var tramo = Id(await TramoAsync(client, e, "A", 90_000, 90_100));

        var vacio = await OkAsync(await client.GetAsync(Ruta(), Ct), Ct);
        vacio.GetProperty("year").GetInt32().Should().Be(Anio);
        vacio.GetProperty("items").GetArrayLength().Should().Be(0);
        vacio.GetProperty("bands").EnumerateArray().Should().Contain(t => Id(t) == tramo);
        vacio.GetProperty("classes").EnumerateArray().Should().Contain(c => Id(c) == e.Clase && c.GetProperty("isActive").GetBoolean())
            .And.Contain(c => Id(c) == e.ClaseInactiva && !c.GetProperty("isActive").GetBoolean());

        var guardado = await PutOkAsync(client, (e.Clase, tramo, 1, null), (e.OtraClase, tramo, Maximo, null));

        Celda(guardado, e.Clase, tramo)!.Value.GetProperty("amountCop").GetInt64().Should().Be(1);
        Celda(guardado, e.OtraClase, tramo)!.Value.GetProperty("amountCop").GetInt64().Should().Be(Maximo);
        guardado.GetProperty("bands").EnumerateArray().Single(t => Id(t) == tramo).GetProperty("hasTariffs").GetBoolean().Should().BeTrue();
        var releido = await OkAsync(await client.GetAsync(Ruta(), Ct), Ct);
        foreach (var clase in new[] { e.Clase, e.OtraClase })
        {
            Celda(releido, clase, tramo)!.Value.GetRawText().Should().Be(Celda(guardado, clase, tramo)!.Value.GetRawText());
            Fecha(Celda(guardado, clase, tramo)!.Value).Should().Be(await e.Sql.EscalarAsync<DateTime>(
                $"SELECT created_at FROM {Tabla} WHERE tariff_year = {Anio} AND vehicle_tariff_class_id = '{clase}'", Ct));
        }

        (await FilasAsync(e)).Should().Be(2);

        var corregido = await PutOkAsync(client, (e.Clase, tramo, 5, 0));
        var version = Celda(corregido, e.Clase, tramo)!.Value.GetProperty("rowVersion").GetInt64();
        version.Should().Be(1);
        Celda(await PutOkAsync(client, (e.Clase, tramo, null, version)), e.Clase, tramo).Should().BeNull();
        await PutOkAsync(client, (e.Clase, tramo, 6, null));
        (await FilasAsync(e)).Should().Be(3, "retirar es borrado lógico");
    }

    [Fact]
    public async Task AC1_LaMigracionNoSiembraCortesNiMontos()
    {
        await using var b = await BaseEfimera.CrearAsync(BaseEfimera.Migracion231, Ct);
        (await b.EscalarAsync<long>($"SELECT (SELECT count(*) FROM {TablaTramos}) + (SELECT count(*) FROM {Tabla})")).Should().Be(0);
    }

    [Fact]
    public async Task AC1_ClaseOTramoInactivo_SoloPermiteRetirar()
    {
        await using var e = await Escenario.CrearAsync(factory);
        using var client = ClienteAdmin(factory);
        var tramo = await TramoAsync(client, e, "A", 90_000, 90_100);
        var id = Id(tramo);
        await e.Sql.EjecutarAsync(Prima(e.ClaseInactiva, id), Ct);
        await PutOkAsync(client, (e.Clase, id, 5, null));

        await RechazaAsync(client, "clase_inactiva", 1, (e.OtraClase, id, 1, null), (e.ClaseInactiva, id, 2, 0));
        await OkAsync(await EditarAsync(client, tramo, isActive: false), Ct);
        await RechazaAsync(client, "tramo_inactivo", 0, (e.Clase, id, 6, 0));

        var r = await PutOkAsync(client, (e.Clase, id, null, 0), (e.ClaseInactiva, id, null, 0));
        r.GetProperty("items").GetArrayLength().Should().Be(0);
    }

    // ── AC2 ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC2_ElMotorSabeQueFalta_YNuncaRecibeUnMontoInventado()
    {
        await using var e = await Escenario.CrearAsync(factory);
        using var client = ClienteAdmin(factory);
        var bajo = Id(await TramoAsync(client, e, "A", 90_000, 90_100));
        var inactivo = await TramoAsync(client, e, "B", 90_200, 90_300);
        var abierto = Id(await TramoAsync(client, e, "C", 90_400, null));
        await PutOkAsync(client, (e.Clase, bajo, 10, null), (e.Clase, Id(inactivo), 20, null), (e.Clase, abierto, 30, null));
        await OkAsync(await EditarAsync(client, inactivo, isActive: false), Ct);
        using var scope = factory.Services.CreateScope();
        var motor = scope.ServiceProvider.GetRequiredService<ISoatTariffRepository>();

        foreach (var (cc, monto, tramo) in new[] { (90_000, 10L, bajo), (90_100, 10, bajo), (90_400, 30, abierto), (99_999, 30, abierto) })
        {
            var fila = await e.Sql.EscalarAsync<Guid>(
                $"SELECT id FROM {Tabla} WHERE tariff_year = {Anio} AND soat_displacement_band_id = '{tramo}'", Ct);
            (await motor.FindTariffAsync(Anio, e.Clase, cc, Ct))
                .Should().Be(new SoatTariffLookup(SoatTariffLookupStatus.Disponible, monto, fila), $"{cc} cc: los límites están incluidos");
        }

        (await motor.FindTariffAsync(Anio, e.Clase, null, Ct)).Should().Be(new SoatTariffLookup(SoatTariffLookupStatus.SinCilindraje, null, null));
        foreach (var cc in new[] { -1, 90_101, 90_250 })
            (await motor.FindTariffAsync(Anio, e.Clase, cc, Ct))
                .Should().Be(new SoatTariffLookup(SoatTariffLookupStatus.SinTramo, null, null), $"{cc} cc: hueco o tramo inactivo");
        var sinTarifa = new SoatTariffLookup(SoatTariffLookupStatus.SinTarifa, null, null);
        (await motor.FindTariffAsync(AnioSinCabecera, e.Clase, 90_000, Ct)).Should().Be(sinTarifa);
        (await motor.FindTariffAsync(Anio, e.OtraClase, 90_000, Ct)).Should().Be(sinTarifa);
        await PutOkAsync(client, (e.Clase, bajo, null, 0));
        (await motor.FindTariffAsync(Anio, e.Clase, 90_000, Ct)).Should().Be(sinTarifa, "retirada");
    }

    [Fact]
    public async Task AC2_SF1_SoloSuperAdmin_LeeOEscribe()
    {
        await using var e = await Escenario.CrearAsync(factory);
        var tramo = new { code = e.Codigo("A"), name = "x", minCc = 90_000, maxCc = 90_100, isActive = true, rowVersion = 0 };
        await SoloSuperAdminAsync(
            factory,
            r => r.StartsWith("/api/v1/admin/plataforma/soat-", StringComparison.Ordinal),
            5,
            [
                (HttpMethod.Get, Tramos, null),
                (HttpMethod.Post, Tramos, tramo),
                (HttpMethod.Put, $"{Tramos}/{Guid.NewGuid()}", tramo),
                (HttpMethod.Get, Ruta(), null),
                (HttpMethod.Put, Ruta(), Lote((e.Clase, Guid.NewGuid(), 1, null))),
            ],
            Ct);
        (await e.Sql.EscalarAsync<long>($"SELECT count(*) FROM {TablaTramos} WHERE code LIKE '{e.Prefijo}%'", Ct)).Should().Be(0);
    }

    // ── Tramos: reglas ──────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("""{"code":"A\n","name":"x","minCc":90000,"maxCc":null}""", "codigo_invalido")]
    [InlineData("""{"code":"a1","name":"x","minCc":90000,"maxCc":null}""", "codigo_invalido")]
    [InlineData("""{"code":"A\u0661","name":"x","minCc":90000,"maxCc":null}""", "codigo_invalido")]
    [InlineData("""{"code":"A\u0000","name":"x","minCc":90000,"maxCc":null}""", "codigo_invalido")]
    [InlineData("""{"code":"AAAAAAAAAABBBBBBBBBBCCCCCCCCCCDDDDDDDDDDE","name":"x","minCc":90000,"maxCc":null}""", "codigo_invalido")]
    [InlineData("""{"name":"x","minCc":90000,"maxCc":null}""", "codigo_invalido")]
    [InlineData("""{"code":"A1","name":"  ","minCc":90000,"maxCc":null}""", "nombre_obligatorio")]
    [InlineData("""{"code":"A1","minCc":90000,"maxCc":null}""", "nombre_obligatorio")]
    [InlineData("""{"code":"A1","name":"x\u0000","minCc":90000,"maxCc":null}""", "nombre_invalido")]
    [InlineData("""{"code":"A1","name":"aaaaaaaaaabbbbbbbbbbccccccccccddddddddddeeeeeeeeeeffffffffffgggggggggghhhhhhhhhhi","minCc":90000,"maxCc":null}""", "nombre_invalido")]
    [InlineData("""{"code":"A1","name":"x","maxCc":null}""", "rango_invalido")]
    [InlineData("""{"code":"A1","name":"x","minCc":-1,"maxCc":null}""", "rango_invalido")]
    [InlineData("""{"code":"A1","name":"x","minCc":100000,"maxCc":null}""", "rango_invalido")]
    [InlineData("""{"code":"A1","name":"x","minCc":90000.5,"maxCc":null}""", "rango_invalido")]
    [InlineData("""{"code":"A1","name":"x","minCc":90001,"maxCc":90000}""", "rango_invalido")]
    [InlineData("""{"code":"A1","name":"x","minCc":90000,"maxCc":100000}""", "rango_invalido")]
    [InlineData("""{"code":"A1","name":"x","minCc":90000}""", "rango_invalido")]
    public async Task SF16_TramoInvalido_422(string cuerpo, string error)
    {
        using var client = ClienteAdmin(factory);
        using var contenido = new StringContent(cuerpo, System.Text.Encoding.UTF8, "application/json");
        await ErrorAsync(await client.PostAsync(Tramos, contenido, Ct), HttpStatusCode.UnprocessableEntity, error, null, Ct);
    }

    [Fact]
    public async Task Tramos_CodigoUnicoTambienEntreInactivos_YSinTraslapeEntreActivos()
    {
        await using var e = await Escenario.CrearAsync(factory);
        using var client = ClienteAdmin(factory);
        var a = await TramoAsync(client, e, "A", 90_000, 90_100);

        await ErrorAsync(await AltaAsync(client, e.Codigo("A"), 90_000, 90_100), HttpStatusCode.Conflict, "tramo_duplicado", null, Ct);
        await ErrorAsync(await AltaAsync(client, e.Codigo("B"), 90_100, null), HttpStatusCode.UnprocessableEntity, "tramo_traslapado", null, Ct);
        a = await OkAsync(await EditarAsync(client, a, isActive: false), Ct);
        await ErrorAsync(await AltaAsync(client, e.Codigo("A"), 95_000, null), HttpStatusCode.Conflict, "tramo_duplicado", null, Ct);
        await TramoAsync(client, e, "B", 90_050, null);
        await ErrorAsync(await EditarAsync(client, a, isActive: true), HttpStatusCode.UnprocessableEntity, "tramo_traslapado", null, Ct);
    }

    [Fact]
    public async Task Tramos_Edicion_InexistenteVersionYDatosObligatorios()
    {
        await using var e = await Escenario.CrearAsync(factory);
        using var client = ClienteAdmin(factory);
        var a = await TramoAsync(client, e, "A", 90_000, 90_100);
        var ruta = $"{Tramos}/{Id(a)}";

        await ErrorAsync(
            await client.PutAsJsonAsync($"{Tramos}/{Guid.NewGuid()}", new { name = "x", minCc = 90_000, maxCc = 90_100, isActive = true, rowVersion = 0 }, Ct),
            HttpStatusCode.NotFound, "tramo_no_encontrado", null, Ct);
        foreach (var version in new[] { "", ",\"rowVersion\":7" })
            await ErrorAsync(
                await PutJsonAsync(client, ruta, $$"""{"name":"x","minCc":90000,"maxCc":90100,"isActive":true{{version}}}""", Ct),
                HttpStatusCode.Conflict, "conflicto_concurrencia", null, Ct);
        foreach (var (cuerpo, error) in new[]
                 {
                     ("""{"name":"x","minCc":90000,"maxCc":90100,"rowVersion":0}""", "estado_obligatorio"),
                     ("""{"name":" ","minCc":90000,"maxCc":90100,"isActive":true,"rowVersion":0}""", "nombre_obligatorio"),
                     ("""{"name":"x","minCc":90000,"isActive":true,"rowVersion":0}""", "rango_invalido"),
                 })
            await ErrorAsync(await PutJsonAsync(client, ruta, cuerpo, Ct), HttpStatusCode.UnprocessableEntity, error, null, Ct);

        var r = await OkAsync(await PutJsonAsync(client, ruta,
            """{"code":"OTRO","name":"y","minCc":90000,"maxCc":90100,"isActive":true,"rowVersion":0}""", Ct), Ct);
        r.GetProperty("code").GetString().Should().Be(e.Codigo("A"), "el código es inmutable");
    }

    [Fact]
    public async Task Tramos_ConTarifas_CambianNombreYEstado_PeroNoLimites()
    {
        await using var e = await Escenario.CrearAsync(factory);
        using var client = ClienteAdmin(factory);
        var a = await TramoAsync(client, e, "A", 90_000, 90_100);
        await PutOkAsync(client, (e.Clase, Id(a), 1, null));

        await ErrorAsync(await EditarAsync(client, a, maxCc: 90_050), HttpStatusCode.UnprocessableEntity, "tramo_con_tarifas", null, Ct);
        a = await OkAsync(await EditarAsync(client, a, name: "Otro", isActive: false), Ct);
        a.GetProperty("hasTariffs").GetBoolean().Should().BeTrue();
        await PutOkAsync(client, (e.Clase, Id(a), null, 0));
        await OkAsync(await EditarAsync(client, a, maxCc: 90_050), Ct);
    }

    // ── SF-13 ───────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task SF13_TarifaEnCurso_ElCambioDeLimitesEsperaYSeRechaza()
    {
        await using var e = await Escenario.CrearAsync(factory);
        using var client = ClienteAdmin(factory);
        var a = await TramoAsync(client, e, "A", 90_000, 90_100);
        await using var otra = await e.Sql.AbrirAsync(Ct);
        await using var tx = await otra.BeginTransactionAsync(Ct);
        await using (var alta = new NpgsqlCommand(Prima(e.Clase, Id(a)), otra, tx))
            await alta.ExecuteNonQueryAsync(Ct);

        var cambio = EditarAsync(client, a, maxCc: 90_050);
        (await e.Sql.QuedaBloqueadaAsync("soat_displacement_bands%FOR UPDATE", cambio, Ct)).Should().BeTrue();
        await tx.CommitAsync(Ct);

        await ErrorAsync(await cambio, HttpStatusCode.UnprocessableEntity, "tramo_con_tarifas", null, Ct);
        (await e.Sql.EscalarAsync<int>($"SELECT max_cc FROM {TablaTramos} WHERE id = '{Id(a)}'", Ct)).Should().Be(90_100);
    }

    [Fact]
    public async Task SF13_CambioDeLimitesEnCurso_LaTarifaEsperaYDaConflicto()
    {
        await using var e = await Escenario.CrearAsync(factory);
        using var client = ClienteAdmin(factory);
        var a = Id(await TramoAsync(client, e, "A", 90_000, 90_100));
        await using var otra = await e.Sql.AbrirAsync(Ct);
        await using var tx = await otra.BeginTransactionAsync(Ct);
        await using (var cambio = new NpgsqlCommand($"UPDATE {TablaTramos} SET max_cc = 90050 WHERE id = '{a}'", otra, tx))
            await cambio.ExecuteNonQueryAsync(Ct);

        var alta = client.PutAsJsonAsync(Ruta(), Lote((e.OtraClase, a, null, null), (e.Clase, a, 1, null)), Ct);
        (await e.Sql.QuedaBloqueadaAsync("soat_displacement_bands%FOR SHARE", alta, Ct)).Should().BeTrue();
        await tx.CommitAsync(Ct);

        await ErrorAsync(await alta, HttpStatusCode.Conflict, "conflicto_concurrencia", 0, Ct);
        (await FilasAsync(e)).Should().Be(0);
    }

    // ── Carreras y cortes en los tramos ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Tramos_DosAltasSimultaneasQueSeCruzan_UnaEntraYOtraSeRechaza()
    {
        await using var e = await Escenario.CrearAsync(factory);
        var (uno, dos) = ALaVez(EntityState.Added);
        await using var f1 = CotizacionTestSupport.ConInterceptores(factory, uno);
        await using var f2 = CotizacionTestSupport.ConInterceptores(factory, dos);
        using var c1 = ClienteAdmin(f1);
        using var c2 = ClienteAdmin(f2);

        await UnaEntraYOtraSeTraslapaAsync(
            HttpStatusCode.Created,
            AltaAsync(c1, e.Codigo("A"), 90_000, 90_100),
            AltaAsync(c2, e.Codigo("B"), 90_050, 90_200));

        (uno.Disparos + dos.Disparos).Should().Be(2);
        (await e.Sql.EscalarAsync<long>($"SELECT count(*) FROM {TablaTramos} WHERE code LIKE '{e.Prefijo}%'", Ct)).Should().Be(1);
    }

    [Fact]
    public async Task Tramos_DosEdicionesSimultaneasQueSeCruzan_UnaEntraYOtraSeRechaza()
    {
        await using var e = await Escenario.CrearAsync(factory);
        using var previo = ClienteAdmin(factory);
        var a = await TramoAsync(previo, e, "A", 90_000, 90_100);
        a = await OkAsync(await EditarAsync(previo, a, isActive: false), Ct);
        var b = await TramoAsync(previo, e, "B", 90_050, 90_200);
        b = await OkAsync(await EditarAsync(previo, b, isActive: false), Ct);
        var (uno, dos) = ALaVez(EntityState.Modified);
        await using var f1 = CotizacionTestSupport.ConInterceptores(factory, uno);
        await using var f2 = CotizacionTestSupport.ConInterceptores(factory, dos);
        using var c1 = ClienteAdmin(f1);
        using var c2 = ClienteAdmin(f2);

        await UnaEntraYOtraSeTraslapaAsync(
            HttpStatusCode.OK, EditarAsync(c1, a, isActive: true), EditarAsync(c2, b, isActive: true));

        (uno.Disparos + dos.Disparos).Should().Be(2);
        (await e.Sql.EscalarAsync<long>(
                $"SELECT count(*) FROM {TablaTramos} WHERE code LIKE '{e.Prefijo}%' AND is_active", Ct))
            .Should().Be(1);
    }

    [Fact]
    public async Task Tramos_CorteDespuesDeGuardarElAlta_201YUnaFila()
    {
        await using var e = await Escenario.CrearAsync(factory);
        var corte = new CorteTrasGuardar();
        await using var conCorte = CotizacionTestSupport.ConInterceptores(factory, corte);
        using var client = ClienteAdmin(conCorte);

        var alta = await TramoAsync(client, e, "A", 90_000, 90_100);

        corte.Disparos.Should().Be(1);
        (await e.Sql.EscalarAsync<long>($"SELECT count(*) FROM {TablaTramos} WHERE code LIKE '{e.Prefijo}%'", Ct)).Should().Be(1);
        (await e.Sql.EscalarAsync<DateTime>($"SELECT created_at FROM {TablaTramos} WHERE id = '{Id(alta)}'", Ct)).Should().Be(Fecha(alta));
    }

    // ── Seguridad común ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task SF3_SinActorNoEscribe_YCadaPasoDejaSuAutor()
    {
        await using var e = await Escenario.CrearAsync(factory);
        Guid crea = Guid.NewGuid(), edita = Guid.NewGuid(), retira = Guid.NewGuid();
        using var c1 = ClienteAdmin(factory, crea);
        using var c2 = ClienteAdmin(factory, edita);
        using var c3 = ClienteAdmin(factory, retira);
        var tramo = await TramoAsync(c1, e, "A", 90_000, 90_100);
        foreach (var sub in CotizacionTestSupport.SubsSinActor)
        {
            using var anonimo = CotizacionTestSupport.Cliente(factory, CotizacionTestSupport.TokenConSub("SuperAdmin", sub));
            foreach (var r in new[]
                     {
                         await AltaAsync(anonimo, e.Codigo("B"), 95_000, null),
                         await EditarAsync(anonimo, tramo, name: "z"),
                         await anonimo.PutAsJsonAsync(Ruta(), Lote((e.Clase, Id(tramo), 1, null)), Ct),
                     })
                await ErrorAsync(r, HttpStatusCode.Unauthorized, "actor_requerido", null, Ct);
        }

        (await FilasAsync(e)).Should().Be(0);
        await OkAsync(await EditarAsync(c2, tramo, name: "y"), Ct);
        await PutOkAsync(c1, (e.Clase, Id(tramo), 1, null));
        await PutOkAsync(c2, (e.Clase, Id(tramo), 2, 0));
        await PutOkAsync(c3, (e.Clase, Id(tramo), null, 1));

        (await AutoresAsync(e, "soat_displacement_bands", Id(tramo))).Should().Be($"{crea} {crea}/{edita}");
        var id = await e.Sql.EscalarAsync<Guid>($"SELECT id FROM {Tabla} WHERE tariff_year = {Anio}", Ct);
        (await AutoresAsync(e, "soat_renewal_tariffs", id)).Should().Be($"{crea} {crea}/{edita} {crea}/{edita}/{retira}");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("1000000000000")]
    [InlineData("9223372036854775807")]
    [InlineData("\"5\"")]
    public async Task SF4_MontoInvalido_422_YNoGuardaNadaDelLote(string monto)
    {
        await using var e = await Escenario.CrearAsync(factory);
        using var client = ClienteAdmin(factory);
        var a = Id(await TramoAsync(client, e, "A", 90_000, 90_100));

        await ErrorAsync(
            await PutJsonAsync(client, Ruta(),
                $$"""
                {"items":[{"vehicleTariffClassId":"{{e.OtraClase}}","soatDisplacementBandId":"{{a}}","amountCop":1},
                          {"vehicleTariffClassId":"{{e.Clase}}","soatDisplacementBandId":"{{a}}","amountCop":{{monto}}}]}
                """, Ct),
            HttpStatusCode.UnprocessableEntity, "monto_invalido", 1, Ct);
        (await FilasAsync(e)).Should().Be(0);
    }

    [Fact]
    public async Task SF4_LoteVacioExcesivoRepetidoODesconocido()
    {
        var captura = new CapturaSql();
        await using var conCaptura = CotizacionTestSupport.ConInterceptores(factory, captura);
        await using var e = await Escenario.CrearAsync(factory);
        using var client = ClienteAdmin(conCaptura);
        var a = Id(await TramoAsync(client, e, "A", 90_000, 90_100));
        captura.Reiniciar();

        await RechazaAsync(client, "sin_cambios", null);
        await RechazaAsync(client, "limite_elementos", null,
            Enumerable.Range(0, 501).Select(_ => (Guid.NewGuid(), a, (long?)1, (long?)null)).ToArray());
        captura.Sql.Should().NotContain(q => q.Contains("company_tariff_years", StringComparison.Ordinal)
            || q.Contains("soat_", StringComparison.Ordinal), "el tope se revisa antes de tocar la base");

        await RechazaAsync(client, "celda_duplicada", 1, (e.Clase, a, 1, null), (e.Clase, a, 2, null));
        await RechazaAsync(client, "clase_no_encontrada", 1, (e.Clase, a, 1, null), (Guid.NewGuid(), a, 2, null));
        await RechazaAsync(client, "tramo_no_encontrado", 1, (e.Clase, a, 1, null), (e.Clase, Guid.NewGuid(), 2, null));
        (await FilasAsync(e)).Should().Be(0);
    }

    [Fact]
    public async Task SF5_FalloTransitorio_200SoloPorqueLaBaseCambio()
    {
        await using var e = await Escenario.CrearAsync(factory);
        using var previo = ClienteAdmin(factory);
        var a = await TramoAsync(previo, e, "A", 90_000, 90_100);
        await PutOkAsync(previo, (e.Clase, Id(a), 1, null));
        var corteTarifa = new AccionAntesDeGuardar("soat_renewal_tariffs", EntityState.Modified, AccionAntesDeGuardar.CorteTransitorio);
        var corteAlta = new AccionAntesDeGuardar("soat_displacement_bands", EntityState.Added, AccionAntesDeGuardar.CorteTransitorio);
        var corteEdicion = new AccionAntesDeGuardar("soat_displacement_bands", EntityState.Modified, AccionAntesDeGuardar.CorteTransitorio);
        await using var conCorte = CotizacionTestSupport.ConInterceptores(factory, corteTarifa, corteAlta, corteEdicion);
        using var client = ClienteAdmin(conCorte);

        await PutOkAsync(client, (e.Clase, Id(a), 2, 0));
        await TramoAsync(client, e, "B", 95_000, null);
        await OkAsync(await EditarAsync(client, a, name: "Tras el corte"), Ct);

        new[] { corteTarifa.Disparos, corteAlta.Disparos, corteEdicion.Disparos }.Should().Equal(1, 1, 1);
        (await e.Sql.EscalarAsync<long>($"SELECT amount_cop FROM {Tabla} WHERE tariff_year = {Anio}", Ct)).Should().Be(2);
        (await e.Sql.EscalarAsync<long>($"SELECT count(*) FROM {TablaTramos} WHERE code = '{e.Codigo("B")}'", Ct)).Should().Be(1);
        (await e.Sql.EscalarAsync<string>($"SELECT name FROM {TablaTramos} WHERE id = '{Id(a)}'", Ct)).Should().Be("Tras el corte");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SF5_CarreraODosPutIguales_409SinTextoDePostgres(bool existe)
    {
        await using var e = await Escenario.CrearAsync(factory);
        using var previo = ClienteAdmin(factory);
        var a = Id(await TramoAsync(previo, e, "A", 90_000, 90_100));
        if (existe)
        {
            await PutOkAsync(previo, (e.Clase, a, 1, null));
            await ErrorAsync(await previo.PutAsJsonAsync(Ruta(), Lote((e.OtraClase, a, 9, null), (e.Clase, a, 1, null)), Ct),
                HttpStatusCode.Conflict, "conflicto_concurrencia", 1, Ct);
        }

        var carrera = new AccionAntesDeGuardar(
            "soat_renewal_tariffs",
            existe ? EntityState.Modified : EntityState.Added,
            AccionAntesDeGuardar.CambioAjeno(existe
                ? $"UPDATE {Tabla} SET amount_cop = 50 WHERE tariff_year = {Anio}"
                : Prima(e.Clase, a, 25) + ";" + Prima(e.OtraClase, a, 25)));
        await using var conCarrera = CotizacionTestSupport.ConInterceptores(factory, carrera);
        using var client = ClienteAdmin(conCarrera);

        await ErrorAsync(
            await client.PutAsJsonAsync(Ruta(), Lote((e.OtraClase, a, 2, null), (e.Clase, a, 3, existe ? 0 : null)), Ct),
            HttpStatusCode.Conflict, "conflicto_concurrencia", existe ? 1 : 0, Ct);
        (await e.Sql.EscalarAsync<decimal>($"SELECT sum(amount_cop) FROM {Tabla} WHERE tariff_year = {Anio}", Ct)).Should().Be(50);
    }

    [Fact]
    public async Task Contrato_AnioQueNoAplica()
    {
        await using var e = await Escenario.CrearAsync(factory);
        using var client = ClienteAdmin(factory);
        foreach (var (anio, status, error) in new[]
                 {
                     ((int)AnioSinCabecera, HttpStatusCode.NotFound, "anio_no_encontrado"),
                     (2019, HttpStatusCode.UnprocessableEntity, "anio_invalido"),
                     (2101, HttpStatusCode.UnprocessableEntity, "anio_invalido"),
                 })
        {
            await ErrorAsync(await client.GetAsync(Ruta(anio), Ct), status, error, null, Ct);
            await ErrorAsync(await client.PutAsJsonAsync(Ruta(anio), Lote((e.Clase, Guid.NewGuid(), 1, null)), Ct), status, error, null, Ct);
        }
    }

    // ── Soporte ─────────────────────────────────────────────────────────────────────────────────

    private static string Ruta(int anio = Anio) => $"/api/v1/admin/plataforma/soat-renewal-tariffs/{anio}";

    private static DateTime Fecha(JsonElement e) => e.GetProperty("updatedAt").GetDateTimeOffset().UtcDateTime;

    /// <summary>Dos interceptores que se esperan: ninguno guarda su tramo hasta que el otro también está listo.</summary>
    private static (AccionAntesDeGuardar Uno, AccionAntesDeGuardar Dos) ALaVez(EntityState estado)
    {
        var llegaron = 0;
        var listos = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Func<DbContext, Task> esperar = _ =>
        {
            if (Interlocked.Increment(ref llegaron) == 2)
                listos.SetResult();
            return listos.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        };
        return (new AccionAntesDeGuardar("soat_displacement_bands", estado, esperar),
            new AccionAntesDeGuardar("soat_displacement_bands", estado, esperar));
    }

    private static async Task UnaEntraYOtraSeTraslapaAsync(HttpStatusCode exito, params Task<HttpResponseMessage>[] peticiones)
    {
        var respuestas = (await Task.WhenAll(peticiones)).OrderBy(r => r.StatusCode).ToList();
        await OkAsync(respuestas[0], Ct, exito);
        await ErrorAsync(respuestas[1], HttpStatusCode.UnprocessableEntity, "tramo_traslapado", null, Ct);
    }

    /// <summary>La base guardó, pero la respuesta se perdió: EF lo ve como un corte transitorio y reintenta.</summary>
    private sealed class CorteTrasGuardar : SaveChangesInterceptor
    {
        private int _disparos;

        public int Disparos => _disparos;

        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default) =>
            eventData.Context!.ChangeTracker.Entries<SoatDisplacementBand>().Any() && Interlocked.Exchange(ref _disparos, 1) == 0
                ? throw new NpgsqlException("corte simulado tras guardar", new TimeoutException())
                : ValueTask.FromResult(result);
    }

    private static Guid Id(JsonElement e) => e.GetProperty("id").GetGuid();

    private static string Prima(Guid clase, Guid tramo, long monto = 5) =>
        $"""
        INSERT INTO {Tabla} (tariff_year, vehicle_tariff_class_id, soat_displacement_band_id, amount_cop)
        VALUES ({Anio}, '{clase}', '{tramo}', {monto})
        """;

    private static object Lote(params (Guid Clase, Guid Tramo, long? Monto, long? Version)[] items) =>
        new
        {
            items = items.Select(i => new
            {
                vehicleTariffClassId = i.Clase,
                soatDisplacementBandId = i.Tramo,
                amountCop = i.Monto,
                rowVersion = i.Version,
            }),
        };

    private static async Task<JsonElement> PutOkAsync(
        HttpClient client, params (Guid Clase, Guid Tramo, long? Monto, long? Version)[] items) =>
        await OkAsync(await client.PutAsJsonAsync(Ruta(), Lote(items), Ct), Ct);

    private static async Task RechazaAsync(
        HttpClient client, string error, int? indice, params (Guid Clase, Guid Tramo, long? Monto, long? Version)[] items) =>
        await ErrorAsync(await client.PutAsJsonAsync(Ruta(), Lote(items), Ct), HttpStatusCode.UnprocessableEntity, error, indice, Ct);

    private static Task<HttpResponseMessage> AltaAsync(HttpClient client, string codigo, int min, int? max) =>
        client.PostAsJsonAsync(Tramos, new { code = codigo, name = "Tramo " + codigo, minCc = min, maxCc = max }, Ct);

    private static async Task<JsonElement> TramoAsync(HttpClient client, Escenario e, string letra, int min, int? max) =>
        await OkAsync(await AltaAsync(client, e.Codigo(letra), min, max), Ct, HttpStatusCode.Created);

    /// <summary>PUT con los datos del tramo leído, salvo lo que se cambie.</summary>
    private static Task<HttpResponseMessage> EditarAsync(
        HttpClient client, JsonElement tramo, string? name = null, int? maxCc = null, bool? isActive = null) =>
        client.PutAsJsonAsync(
            $"{Tramos}/{Id(tramo)}",
            new
            {
                name = name ?? tramo.GetProperty("name").GetString(),
                minCc = tramo.GetProperty("minCc").GetInt32(),
                maxCc = maxCc ?? (tramo.GetProperty("maxCc") is { ValueKind: JsonValueKind.Number } m ? m.GetInt32() : null),
                isActive = isActive ?? tramo.GetProperty("isActive").GetBoolean(),
                rowVersion = tramo.GetProperty("rowVersion").GetInt64(),
            },
            Ct);

    private static JsonElement? Celda(JsonElement year, Guid clase, Guid tramo) =>
        year.GetProperty("items").EnumerateArray()
            .Where(i => i.GetProperty("vehicleTariffClassId").GetGuid() == clase
                && i.GetProperty("soatDisplacementBandId").GetGuid() == tramo)
            .Select(i => (JsonElement?)i)
            .SingleOrDefault();

    private static Task<long> FilasAsync(Escenario e) =>
        e.Sql.EscalarAsync<long>($"SELECT count(*) FROM {Tabla} WHERE tariff_year = {Anio}", Ct);

    private static Task<string?> AutoresAsync(Escenario e, string tabla, Guid id) =>
        e.Sql.EscalarAsync<string>(
            $"""
            SELECT string_agg(concat_ws('/', new_data->>'created_by', new_data->>'updated_by', new_data->>'deleted_by'), ' ' ORDER BY changed_at)
            FROM audit.audit_logs WHERE table_name = '{tabla}' AND record_id = '{id}'
            """,
            Ct);

    /// <summary>Clases propias de la prueba y prefijo de sus tramos; todo se borra al terminar.</summary>
    private sealed class Escenario(SqlDirecto sql) : IAsyncDisposable
    {
        private const string PrefijoFijo = "P15298_";

        public SqlDirecto Sql { get; } = sql;
        public Guid Clase { get; } = Guid.NewGuid();
        public Guid OtraClase { get; } = Guid.NewGuid();
        public Guid ClaseInactiva { get; } = Guid.NewGuid();
        public string Prefijo { get; } = PrefijoFijo + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

        public string Codigo(string letra) => Prefijo + letra;

        public bool EsPropio(JsonElement tramo) =>
            tramo.GetProperty("code").GetString()!.StartsWith(Prefijo, StringComparison.Ordinal);

        public static async Task<Escenario> CrearAsync(WebApplicationFactory<Program> factory)
        {
            var e = new Escenario(SqlDirecto.De(factory));
            // Una corrida interrumpida deja sus filas: se borran por el prefijo fijo de esta clase, nunca las ajenas.
            await e.Sql.EjecutarAsync(Limpieza(PrefijoFijo), Ct);
            var ajenos = await e.Sql.EscalarAsync<string>(
                $"SELECT string_agg(code, ', ') FROM {TablaTramos} WHERE is_active AND deleted_at IS NULL AND (max_cc IS NULL OR max_cc >= 90000)", Ct);
            ajenos.Should().BeNull("estas pruebas necesitan libre el rango desde 90 000 cc: retira esos tramos o usa otra base");
            await e.Sql.EjecutarAsync(
                $"""
                INSERT INTO admin.company_tariff_years (year) VALUES ({Anio}) ON CONFLICT (year) DO NOTHING;
                INSERT INTO catalogs.vehicle_tariff_classes (id, code, name, is_active) VALUES
                    ('{e.Clase}', '{e.Prefijo}1', 'Clase 1 15298', true),
                    ('{e.OtraClase}', '{e.Prefijo}2', 'Clase 2 15298', true),
                    ('{e.ClaseInactiva}', '{e.Prefijo}3', 'Clase 3 15298', false);
                """,
                Ct);
            return e;
        }

        public async ValueTask DisposeAsync() =>
            await Sql.EjecutarAsync(
                $"{Limpieza(Prefijo)} DELETE FROM admin.company_tariff_years WHERE year = {Anio};", CancellationToken.None);

        private static string Limpieza(string prefijo) =>
            $"""
            DELETE FROM {Tabla} WHERE vehicle_tariff_class_id IN
                (SELECT id FROM catalogs.vehicle_tariff_classes WHERE starts_with(code, '{prefijo}'));
            DELETE FROM {TablaTramos} WHERE starts_with(code, '{prefijo}');
            DELETE FROM catalogs.vehicle_tariff_classes WHERE starts_with(code, '{prefijo}');
            """;
    }
}
