using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Flotas.Api;
using Flit.Flotas.Api.Modulos.Activos;
using Flit.Flotas.Api.Modulos.Monitores;
using Flit.Flotas.Api.Plataforma;
using Flit.Flotas.Tests.Apoyo;
using FluentAssertions;
using Xunit;

namespace Flit.Flotas.Tests.Flota;

/// <summary>Fase 3: los monitores reparten los vencimientos y muestran la exposición por pilar, sin mezclar empresas.</summary>
public sealed class MonitoresFlotaTests
{
    private const string Base = Program.Prefijo + "/flota";
    private static readonly string[] Ver = [Permisos.FlotaVer];
    private static readonly string[] Gestionar = [Permisos.FlotaVer, Permisos.FlotaGestionar];
    private static readonly DateOnly Hoy = new(2026, 12, 17);

    [Fact]
    public void La_distribucion_separa_vencidos_por_ventana_y_sin_fecha()
    {
        DateOnly?[] fechas = [Hoy.AddDays(-1), Hoy, Hoy.AddDays(7), Hoy.AddDays(8), Hoy.AddDays(30), Hoy.AddDays(31), Hoy.AddDays(61), null];
        var d = MonitoresEndpoints.Distribuir(fechas, Hoy);
        d.Should().Be(new MonitoresEndpoints.Distribucion(1, 2, 2, 1, 1, 1));
        var meses = MonitoresEndpoints.Meses(fechas, Hoy);
        meses.Should().HaveCount(12);
        meses[0].Mes.Should().Be("2026-12");
        meses.Sum(m => m.Vencen).Should().Be(6);
    }

    [Fact]
    public async Task Los_monitores_cuentan_la_flota_propia_y_muestran_los_pilares_con_producto()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiDePrueba.ConBaseAsync();
        if (api.Omitir is not null)
            Assert.Skip(api.Omitir);
        var empresa = Guid.NewGuid();
        api.Productos.Poner(empresa, "flotas", "comparendos", "impuestos");
        api.Comparendos.AgregarPendiente("C1", "AAA111", new DateOnly(2026, 11, 1), 400_000m, "Cobro coactivo");
        api.Impuestos.Poner(new ImpuestoDePlaca("AAA111", "CON_DEUDA", true, 900_000m));
        using var c = api.Cliente(api.Token(empresa, Gestionar));
        using var otra = api.Cliente(api.Token(Guid.NewGuid(), Gestionar));
        (await c.PostAsJsonAsync(Base + "/vehiculos", new { placas = "AAA111 BBB222" }, ct)).EnsureSuccessStatusCode();
        (await otra.PostAsJsonAsync(Base + "/vehiculos", new { placas = "ZZZ999 YYY888 XXX777" }, ct)).EnsureSuccessStatusCode();

        var r = await c.GetAsync(Base + "/monitores", ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        var j = await r.Content.ReadFromJsonAsync<JsonElement>(ct);
        j.GetProperty("evaluadas").GetInt32().Should().Be(2);
        j.GetProperty("soat").GetProperty("distribucion").GetProperty("sinFecha").GetInt32().Should().Be(2);
        j.GetProperty("comparendos").GetProperty("placasConPendientes").GetInt32().Should().Be(1);
        j.GetProperty("comparendos").GetProperty("placas")[0].GetProperty("placa").GetString().Should().Be("AAA111");
        j.GetProperty("impuesto").GetProperty("total").GetDecimal().Should().Be(900_000m);

        using var sinPermiso = api.Cliente(api.Token(empresa, []));
        (await sinPermiso.GetAsync(Base + "/monitores", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Sin_el_producto_los_monitores_de_comparendos_dicen_producto_no_activo_y_no_cero()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiDePrueba.ConBaseAsync();
        if (api.Omitir is not null)
            Assert.Skip(api.Omitir);
        var empresa = Guid.NewGuid();
        api.Productos.Poner(empresa, "flotas");
        using var c = api.Cliente(api.Token(empresa, Gestionar));
        (await c.PostAsJsonAsync(Base + "/vehiculos", new { placas = "AAA111" }, ct)).EnsureSuccessStatusCode();
        var j = await (await c.GetAsync(Base + "/monitores", ct)).Content.ReadFromJsonAsync<JsonElement>(ct);
        j.GetProperty("comparendos").GetProperty("estado").GetString().Should().Be("sin_producto");
        j.GetProperty("impuesto").GetProperty("estado").GetString().Should().Be("sin_producto");
        Ver.Should().NotBeEmpty();
    }
}
