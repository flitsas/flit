using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Flotas.Api;
using Flit.Flotas.Api.Modulos.Activos;
using Flit.Flotas.Api.Plataforma;
using Flit.Flotas.Tests.Apoyo;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Flit.Flotas.Tests.Flota;

/// <summary>
/// Fase 1 de los monitores: la tabla de la flota muestra comparendos e impuesto de cada placa leyendo lo que Comparendos e Impuestos ya informan a Flotas.
/// Se prueba que distingue «cero» de «la compañía no tiene el producto» y de «la fuente falló», que no pregunta a un producto apagado, que cuida a las
/// fuentes (caché y cortacircuitos) y que sin el interruptor no cambia nada.
/// </summary>
public sealed class PilaresFlotaTests
{
    private const string Base = Program.Prefijo + "/flota";
    private static readonly string[] Ver = [Permisos.FlotaVer];
    private static readonly string[] Gestionar = [Permisos.FlotaVer, Permisos.FlotaGestionar];
    private static readonly DateOnly Fecha = new(2026, 11, 1);

    private static async Task<JsonElement> Json(HttpResponseMessage r, CancellationToken ct) => await r.Content.ReadFromJsonAsync<JsonElement>(ct);

    private static async Task<ApiDePrueba> ApiAsync()
    {
        var api = await ApiDePrueba.ConBaseAsync();
        if (api.Omitir is not null)
        {
            await api.DisposeAsync();
            Assert.Skip(api.Omitir);
        }

        return api;
    }

    private static async Task SembrarAsync(HttpClient c, string placas, CancellationToken ct) =>
        (await c.PostAsJsonAsync(Base + "/vehiculos", new { placas }, ct)).EnsureSuccessStatusCode();

    private static JsonElement Fila(JsonElement lista, string placa) => lista.GetProperty("filas").EnumerateArray().Single(f => f.GetProperty("placa").GetString() == placa);

    [Fact]
    public async Task Con_los_productos_activos_muestra_comparendos_pendientes_valor_coactivo_e_impuesto()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        var empresa = Guid.NewGuid();
        api.Productos.Poner(empresa, "flotas", "comparendos", "impuestos");
        api.Comparendos.Agregar("C1", "AAA111", Fecha, 500_000m);
        api.Comparendos.AgregarPendiente("C2", "AAA111", Fecha, 300_000m, "Cobro coactivo");
        api.Impuestos.Poner(new ImpuestoDePlaca("AAA111", "CON_DEUDA", true, 900_000m));
        api.Impuestos.Poner(new ImpuestoDePlaca("BBB222", "AL_DIA", false, null));
        using var c = api.Cliente(api.Token(empresa, Gestionar));
        await SembrarAsync(c, "AAA111 BBB222 CCC333", ct);

        var lista = await Json(await c.GetAsync(Base + "/vehiculos", ct), ct);

        lista.GetProperty("pilares").GetBoolean().Should().BeTrue();
        var a = Fila(lista, "AAA111");
        a.GetProperty("comparendos").GetProperty("estado").GetString().Should().Be("ok");
        a.GetProperty("comparendos").GetProperty("pendientes").GetInt32().Should().Be(2);
        a.GetProperty("comparendos").GetProperty("valor").GetDecimal().Should().Be(800_000m);
        a.GetProperty("comparendos").GetProperty("coactivo").GetInt32().Should().Be(1);
        a.GetProperty("impuesto").GetProperty("situacion").GetString().Should().Be("CON_DEUDA");
        a.GetProperty("impuesto").GetProperty("total").GetDecimal().Should().Be(900_000m);
        Fila(lista, "BBB222").GetProperty("comparendos").GetProperty("pendientes").GetInt32().Should().Be(0);
        Fila(lista, "BBB222").GetProperty("impuesto").GetProperty("situacion").GetString().Should().Be("AL_DIA");
        Fila(lista, "CCC333").GetProperty("impuesto").GetProperty("estado").GetString().Should().Be("sin_dato");
    }

    [Fact]
    public async Task Sin_el_producto_activo_no_dice_cero_y_no_le_pregunta_nada_a_ese_producto()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        var empresa = Guid.NewGuid();
        api.Productos.Poner(empresa, "flotas"); // solo Flotas
        api.Comparendos.Agregar("C1", "AAA111", Fecha, 500_000m);
        using var c = api.Cliente(api.Token(empresa, Gestionar));
        await SembrarAsync(c, "AAA111", ct);

        var fila = Fila(await Json(await c.GetAsync(Base + "/vehiculos", ct), ct), "AAA111");

        fila.GetProperty("comparendos").GetProperty("estado").GetString().Should().Be("sin_producto");
        fila.GetProperty("impuesto").GetProperty("estado").GetString().Should().Be("sin_producto");
        api.Comparendos.Llamadas.Should().Be(0);
        api.Impuestos.Llamadas.Should().Be(0);
    }

    [Fact]
    public async Task Si_una_fuente_falla_ese_pilar_queda_no_disponible_y_la_flota_sigue_respondiendo()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        var empresa = Guid.NewGuid();
        api.Productos.Poner(empresa, "flotas", "comparendos", "impuestos");
        api.Comparendos.Fallo = true;
        api.Impuestos.Poner(new ImpuestoDePlaca("AAA111", "AL_DIA", false, null));
        using var c = api.Cliente(api.Token(empresa, Gestionar));
        await SembrarAsync(c, "AAA111", ct);

        var respuesta = await c.GetAsync(Base + "/vehiculos", ct);

        respuesta.StatusCode.Should().Be(HttpStatusCode.OK);
        var fila = Fila(await Json(respuesta, ct), "AAA111");
        fila.GetProperty("comparendos").GetProperty("estado").GetString().Should().Be("no_disponible");
        fila.GetProperty("impuesto").GetProperty("situacion").GetString().Should().Be("AL_DIA");
        fila.GetProperty("soat").ValueKind.Should().Be(JsonValueKind.Object);
    }

    [Fact]
    public async Task Con_ningun_producto_activo_los_pilares_quedan_sin_producto_sin_preguntar_a_nadie()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        var empresa = Guid.NewGuid();
        api.Productos.Poner(empresa); // sin ningún producto activo
        using var c = api.Cliente(api.Token(empresa, Gestionar));
        await SembrarAsync(c, "AAA111", ct);

        var fila = Fila(await Json(await c.GetAsync(Base + "/vehiculos", ct), ct), "AAA111");

        fila.GetProperty("comparendos").GetProperty("estado").GetString().Should().Be("sin_producto");
        api.Comparendos.Llamadas.Should().Be(0);
    }

    [Fact]
    public async Task La_segunda_carga_sale_de_la_cache_y_no_vuelve_a_preguntar()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        var empresa = Guid.NewGuid();
        api.Productos.Poner(empresa, "flotas", "comparendos", "impuestos");
        using var c = api.Cliente(api.Token(empresa, Gestionar));
        await SembrarAsync(c, "AAA111 BBB222", ct);

        await c.GetAsync(Base + "/vehiculos", ct);
        await c.GetAsync(Base + "/vehiculos", ct);

        api.Comparendos.Llamadas.Should().Be(1);
        api.Impuestos.Llamadas.Should().Be(1);
    }

    [Fact]
    public async Task Tras_tres_fallos_seguidos_deja_de_preguntar_a_la_fuente_un_rato()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        var empresa = Guid.NewGuid();
        api.Productos.Poner(empresa, "flotas", "comparendos");
        api.Comparendos.Fallo = true;
        using var c = api.Cliente(api.Token(empresa, Gestionar));
        await SembrarAsync(c, "AAA111", ct);

        for (var i = 0; i < 6; i++)
            await c.GetAsync(Base + "/vehiculos", ct);

        api.Comparendos.Llamadas.Should().Be(3);
    }

    [Fact]
    public async Task Un_comparendo_de_otra_empresa_no_aparece_en_la_tabla()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        var empresa = Guid.NewGuid();
        var otra = Guid.NewGuid();
        api.Productos.Poner(empresa, "flotas", "comparendos");
        api.Productos.Poner(otra, "flotas", "comparendos");
        using var propia = api.Cliente(api.Token(empresa, Gestionar));
        using var ajena = api.Cliente(api.Token(otra, Gestionar));
        await SembrarAsync(propia, "AAA111", ct);

        var lista = await Json(await ajena.GetAsync(Base + "/vehiculos", ct), ct);

        lista.GetProperty("total").GetInt32().Should().Be(0);
        api.Comparendos.Llamadas.Should().Be(0);
    }

    [Fact]
    public async Task La_exposicion_suma_toda_la_flota_y_respeta_el_permiso_de_ver()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        var empresa = Guid.NewGuid();
        api.Productos.Poner(empresa, "flotas", "comparendos", "impuestos");
        api.Comparendos.Agregar("C1", "AAA111", Fecha, 500_000m);
        api.Comparendos.AgregarPendiente("C2", "BBB222", Fecha, 250_000m, "Cobro coactivo");
        api.Impuestos.Poner(new ImpuestoDePlaca("AAA111", "CON_DEUDA", true, 900_000m));
        api.Impuestos.Poner(new ImpuestoDePlaca("BBB222", "COACTIVO", true, 100_000m));
        using var gestor = api.Cliente(api.Token(empresa, Gestionar));
        await SembrarAsync(gestor, "AAA111 BBB222 CCC333", ct);

        var e = (await Json(await api.Cliente(api.Token(empresa, Ver)).GetAsync(Base + "/exposicion", ct), ct)).GetProperty("exposicion");

        e.GetProperty("evaluadas").GetInt32().Should().Be(3);
        e.GetProperty("placasConComparendos").GetInt32().Should().Be(2);
        e.GetProperty("valorComparendos").GetDecimal().Should().Be(750_000m);
        e.GetProperty("comparendosCoactivo").GetInt32().Should().Be(1);
        e.GetProperty("placasConDeudaImpuesto").GetInt32().Should().Be(2);
        e.GetProperty("totalImpuesto").GetDecimal().Should().Be(1_000_000m);
        (await api.Cliente(api.Token(empresa, [])).GetAsync(Base + "/exposicion", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public void El_interruptor_de_los_pilares_viene_apagado_por_defecto_y_el_cortacircuitos_se_cierra_solo()
    {
        var vacia = new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build();
        var reloj = new RelojManual(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
        var cortacircuitos = new Flit.Flotas.Api.Modulos.Pilares.CortacircuitosPilares(reloj);

        vacia.GetValue(Flit.Flotas.Api.Modulos.Pilares.ServicioPilares.ClaveHabilitado, false).Should().BeFalse();
        for (var i = 0; i < Flit.Flotas.Api.Modulos.Pilares.CortacircuitosPilares.Fallos; i++)
            cortacircuitos.Fallo("comparendos");
        cortacircuitos.Permite("comparendos").Should().BeFalse();
        cortacircuitos.Permite("impuestos").Should().BeTrue();
        reloj.Avanzar(Flit.Flotas.Api.Modulos.Pilares.CortacircuitosPilares.Pausa + TimeSpan.FromSeconds(1));
        cortacircuitos.Permite("comparendos").Should().BeTrue();
    }

    private sealed class RelojManual(DateTimeOffset ahora) : TimeProvider
    {
        private DateTimeOffset _ahora = ahora;

        public void Avanzar(TimeSpan t) => _ahora += t;

        public override DateTimeOffset GetUtcNow() => _ahora;
    }
}
