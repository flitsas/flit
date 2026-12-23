using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Tests.Api;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;
using static Flit.Comparendos.Tests.Reportes.EscenarioGerente;

namespace Flit.Comparendos.Tests.Reportes;

/// <summary>HU #14981 (Epic #14971): operación y derechos de petición del gerente.</summary>
public sealed class GerenteAnalisisTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private const string Periodo = "desde=2026-10-01&hasta=2026-10-09";

    /// <summary>
    /// O-1 C29 lunes 28-sep 07:30; O-2 D02 por 2 M el viernes 2-oct a las 23:00; O-3 sin fecha límite (sin notificación);
    /// O-4 con DP favorable a tiempo; O-5 con DP desfavorable tarde e impuesto en junio de 2025; O-6 pagado (no cuenta).
    /// </summary>
    private async Task<(Guid Empresa, HttpClient Cliente, Dictionary<string, Guid> Ids)> EscenarioAsync(CancellationToken ct)
    {
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        var (empresa, cliente, da) = await EmpresaConDpAsync(api, ct);
        var ids = await IngresarAsync(api, empresa,
            Item("O-1", placa: "AAA001"), Item("O-2", placa: "AAA002", valor: 2000000m) with { CodigoInfraccion = "D02", FechaImposicion = new DateOnly(2026, 10, 2) },
            Item("O-3", placa: "AAA003"), Item("O-4", placa: "AAA004"), Item("O-5", placa: "AAA005"), Item("O-6", placa: "AAA006"));
        async Task Poner(string numero, Action<Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<Flit.Comparendos.Api.Persistence.Modelo.Comparendo>> set) =>
            await api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == ids[numero]).ExecuteUpdateAsync(set, ct));
        await Poner("O1", u => u.SetProperty(c => c.HoraImposicion, new TimeOnly(7, 30)));
        await Poner("O2", u => u.SetProperty(c => c.HoraImposicion, new TimeOnly(23, 0)));
        await Poner("O3", u => u.SetProperty(c => c.FechaLimiteGestion, (DateOnly?)null));
        await Poner("O6", u => u.SetProperty(c => c.Pagado, true).SetProperty(c => c.HoraImposicion, new TimeOnly(7, 0)));

        await DpAsync(api, cliente, ids["O4"], da, "Favorable", "2026-10-09", ct);
        await DpAsync(api, cliente, ids["O5"], da, "Desfavorable", "2026-10-09", ct);
        var o5 = ids["O5"];
        await api.EnDbAsync(db => db.DerechosPeticion.Where(d => d.ComparendoId == o5).ExecuteUpdateAsync(u => u.SetProperty(d => d.FechaLimiteRespuestaOt, new DateOnly(2026, 10, 8)), ct));
        await api.EnDbAsync(db => db.CartasDp.Where(c => db.DerechosPeticion.Any(d => d.CartaId == c.Id && d.ComparendoId == o5)).ExecuteUpdateAsync(u => u.SetProperty(c => c.FechaLimiteRespuestaOt, new DateOnly(2026, 10, 8)), ct));
        await Poner("O5", u => u.SetProperty(c => c.FechaImposicion, new DateOnly(2025, 6, 1)));
        return (empresa, cliente, ids);
    }

    [Fact]
    public async Task Operacion_CostosasPorValor_SinNotificacionEsLaBandeja_YHoraPorDia()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (_, cliente, _) = await EscenarioAsync(ct);

        var o = await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/gerente/operacion", ct);
        var costosas = o.GetProperty("infraccionesCostosas").EnumerateArray().ToList();
        costosas.Select(i => (i.GetProperty("codigo").GetString(), i.GetProperty("cantidad").GetInt32())).Should().Equal([("C29", 4), ("D02", 1)], "por valor (O-6 está pagado)");
        costosas.Select(i => i.GetProperty("valor").GetDecimal()).Should().Equal(4 * 604100m, 2000000m);
        foreach (var i in costosas)
            i.GetProperty("cantidad").GetInt32().Should().Be(await TotalBandejaAsync(cliente, $"codigoInfraccion={i.GetProperty("codigo").GetString()}&pagado=false", ct));

        // 5 placas: el 10 % es una, la de 2 M, sobre 2 M + 4 × 604.100.
        o.GetProperty("concentracionValor").GetDecimal().Should().Be(Math.Round(2000000m / (2000000m + (4 * 604100m)), 4));

        var sin = o.GetProperty("sinNotificacion");
        (sin.GetProperty("cantidad").GetInt32(), sin.GetProperty("valor").GetDecimal()).Should().Be((1, 604100m));
        sin.GetProperty("cantidad").GetInt32().Should().Be(await TotalBandejaAsync(cliente, "estadoLegal=SinNotificar&pagado=false", ct));

        var horaDia = o.GetProperty("horaDia");
        var celdas = horaDia.GetProperty("celdas").EnumerateArray().Select(f => f.EnumerateArray().Select(c => c.GetInt32()).ToList()).ToList();
        celdas.Should().HaveCount(7).And.OnlyContain(f => f.Count == 8);
        (celdas[0][2], celdas[4][7], celdas.Sum(f => f.Sum())).Should().Be((1, 1, 2), "lunes 6–9 h y viernes 21–24 h; el pagado no cuenta");
        horaDia.GetProperty("sinHora").GetInt32().Should().Be(3);

        // Con periodo: solo lo impuesto en él (O-2, del 2-oct), y las cifras siguen siendo las de la bandeja con ese periodo.
        var conPeriodo = await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/gerente/operacion?{Periodo}", ct);
        const string imposicion = "imposicionDesde=2026-10-01&imposicionHasta=2026-10-09&pagado=false";
        var primera = conPeriodo.GetProperty("infraccionesCostosas").EnumerateArray().Single();
        primera.GetProperty("codigo").GetString().Should().Be("D02");
        primera.GetProperty("cantidad").GetInt32().Should().Be(await TotalBandejaAsync(cliente, $"codigoInfraccion=D02&{imposicion}", ct));
        conPeriodo.GetProperty("sinNotificacion").GetProperty("cantidad").GetInt32().Should().Be(0)
            .And.Be(await TotalBandejaAsync(cliente, $"estadoLegal=SinNotificar&{imposicion}", ct));
    }

    [Fact]
    public async Task Dp_EnTerminoTipologiasYEdad_ConLaMismaClaveDeLaPestana_YCadaEmpresaLoSuyo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (empresa, cliente, _) = await EscenarioAsync(ct);

        var dp = await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/gerente/dp?{Periodo}", ct);
        (dp.GetProperty("respondidos").GetInt32(), dp.GetProperty("aTiempo").GetInt32()).Should().Be((2, 1), "O-5 respondió después de su fecha límite");

        var pestana = (await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/dp?{Periodo}", ct)).GetProperty("dp");
        var filas = pestana.GetProperty("porOrganismo").EnumerateArray().ToDictionary(f => f.GetProperty("clave").GetString()!);
        foreach (var o in dp.GetProperty("porOrganismo").EnumerateArray())
        {
            var fila = filas[o.GetProperty("clave").GetString()!];
            o.GetProperty("respondidos").GetInt32().Should().Be(fila.GetProperty("favorables").GetInt32() + fila.GetProperty("desfavorables").GetInt32(), "misma clave y mismo corte que la pestaña");
        }

        var tipologia = dp.GetProperty("tipologias").EnumerateArray().Single();
        (tipologia.GetProperty("codigo").GetString(), tipologia.GetProperty("enviados").GetInt32(), tipologia.GetProperty("favorables").GetInt32(),
            tipologia.GetProperty("desfavorables").GetInt32(), tipologia.GetProperty("tasaExito").GetDecimal()).Should().Be(("DA", 2, 1, 1, 0.5m));
        tipologia.GetProperty("valor").GetDecimal().Should().Be(2 * 604100m, "valor al radicar");
        // Sin comparación con la bandeja: tipologia=DA no filtra por fecha de radicación (las tipologías no llevan enlace, contrato).

        // Edad: O-4 a 11 días de la infracción, O-5 a 495 días.
        var edad = dp.GetProperty("edad");
        edad.GetProperty("promedioDias").GetDecimal().Should().Be(253m);
        edad.GetProperty("tramos").EnumerateArray().Select(t => (t.GetProperty("tramo").GetString(), t.GetProperty("cantidad").GetInt32()))
            .Should().Equal(("Menos de 3 meses", 1), ("De 3 a 6 meses", 0), ("De 6 a 12 meses", 0), ("Más de un año", 1));

        // Fuera del periodo, nada; otra empresa, nada y 403 si pide la ajena.
        var vacio = await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/gerente/dp?desde=2026-09-01&hasta=2026-09-30", ct);
        (vacio.GetProperty("respondidos").GetInt32(), vacio.GetProperty("tipologias").GetArrayLength(), vacio.GetProperty("edad").GetProperty("promedioDias").ValueKind)
            .Should().Be((0, 0, JsonValueKind.Null));
        var ajena = api.Cliente(new UsuarioDePrueba(await EmpresaAsync(api, reportes: true), [Permisos.ReportesVer]));
        (await ajena.GetFromJsonAsync<JsonElement>($"{Base}/reportes/gerente/dp?{Periodo}", ct)).GetProperty("respondidos").GetInt32().Should().Be(0);
        (await ajena.GetFromJsonAsync<JsonElement>($"{Base}/reportes/gerente/operacion", ct)).GetProperty("infraccionesCostosas").GetArrayLength().Should().Be(0);
        foreach (var ruta in new[] { "operacion", "dp" })
            (await ajena.GetAsync($"{Base}/reportes/gerente/{ruta}?empresa={empresa}", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden, ruta);
    }
}
