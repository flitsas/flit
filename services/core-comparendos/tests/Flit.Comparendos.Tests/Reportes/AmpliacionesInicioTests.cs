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

/// <summary>
/// HU #14976 (Epic #14971), ampliaciones de respuestas existentes: datosAl, calendario[i].valor, placasPorValor y
/// frentes.cobroCoactivo. Cada cifra es la que da la bandeja con el enlace que arma el Inicio (S2), y sin el módulo de
/// reportes no viaja ningún peso.
/// </summary>
public sealed class AmpliacionesInicioTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private static readonly DateOnly Hoy = new(2026, 10, 9);

    /// <summary>
    /// Siete placas (A1 con tres, A2 con dos, el resto con uno, valores distintos). Caducan: uno el 5-oct (ya pasó, no
    /// cuenta), uno el 20-oct y dos en noviembre; prescribe uno en diciembre. Uno pagado que caduca el 25-oct (no cuenta).
    /// Dos D02, uno C35 y uno en cobro coactivo.
    /// </summary>
    private async Task<(Guid Empresa, Dictionary<string, Guid> Ids)> EscenarioAsync(CancellationToken ct)
    {
        api.Reloj.Hoy(Hoy);
        var empresa = await EmpresaAsync(api, reportes: true);
        var ids = await IngresarAsync(api, empresa,
            Item("I-1", placa: "AAA001", valor: 500000m), Item("I-2", placa: "AAA001", valor: 400000m), Item("I-3", placa: "AAA001", valor: 300000m),
            Item("I-4", placa: "AAA002", valor: 900000m), Item("I-5", placa: "AAA002", valor: 800000m),
            Item("I-6", placa: "AAA003", valor: 2000000m) with { CodigoInfraccion = "D02" }, Item("I-7", placa: "AAA004", valor: 100000m) with { CodigoInfraccion = "D02" },
            Item("I-8", placa: "AAA005", valor: 150000m) with { CodigoInfraccion = "C35" }, Item("I-9", placa: "AAA006", valor: 250000m),
            Item("I-10", placa: "AAA007", valor: 350000m));
        async Task Poner(string numero, Action<Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<Flit.Comparendos.Api.Persistence.Modelo.Comparendo>> set) =>
            await api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == ids[numero]).ExecuteUpdateAsync(set, ct));

        await Poner("I1", u => u.SetProperty(c => c.FechaCaducidad, new DateOnly(2026, 10, 5)));
        await Poner("I2", u => u.SetProperty(c => c.FechaCaducidad, new DateOnly(2026, 10, 20)));
        await Poner("I3", u => u.SetProperty(c => c.FechaCaducidad, new DateOnly(2026, 11, 1)));
        // I-4 caduca y prescribe en noviembre: en el valor del mes va una sola vez (REX).
        await Poner("I4", u => u.SetProperty(c => c.FechaCaducidad, new DateOnly(2026, 11, 30)).SetProperty(c => c.FechaPrescripcion, new DateOnly(2026, 11, 30)));
        await Poner("I5", u => u.SetProperty(c => c.FechaPrescripcion, new DateOnly(2026, 12, 15)));
        await Poner("I9", u => u.SetProperty(c => c.FechaCaducidad, new DateOnly(2026, 10, 25)).SetProperty(c => c.Pagado, true));
        await Poner("I10", u => u.SetProperty(c => c.EnCobroCoactivo, true));
        return (empresa, ids);
    }

    [Fact]
    public async Task Inicio_ConElModulo_CadaCifraNuevaEsLaDeLaBandeja()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (empresa, _) = await EscenarioAsync(ct);
        var gerente = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer, Permisos.ReportesVer]));
        var respuesta = await gerente.GetFromJsonAsync<JsonElement>($"{Base}/comparendos/operacion", ct);
        respuesta.GetProperty("datosAl").ValueKind.Should().Be(JsonValueKind.String);
        var operacion = respuesta.GetProperty("operacion");

        // Placas por valor: top 5 por valor, y cada cantidad es la de placas=X&pagado=false.
        var placas = operacion.GetProperty("placasPorValor").EnumerateArray().ToList();
        placas.Select(p => p.GetProperty("placa").GetString()).Should().Equal("AAA003", "AAA002", "AAA001", "AAA007", "AAA005");
        placas[2].GetProperty("valor").GetDecimal().Should().Be(1200000m, "AAA001 suma sus tres");
        foreach (var p in placas)
            p.GetProperty("cantidad").GetInt32().Should().Be(await TotalBandejaAsync(gerente, $"placas={p.GetProperty("placa").GetString()}&pagado=false", ct));

        // Calendario: cada mes con sus dos enlaces (en el mes en curso desde hoy) y el valor de los dos.
        var calendario = operacion.GetProperty("calendario").EnumerateArray().ToList();
        calendario.Select(m => (m.GetProperty("periodo").GetString(), m.GetProperty("caducan").GetInt32(), m.GetProperty("prescriben").GetInt32(), m.GetProperty("valor").GetDecimal()))
            .Take(3).Should().Equal(("2026-10", 1, 0, 400000m), ("2026-11", 2, 1, 1200000m), ("2026-12", 0, 1, 800000m));
        foreach (var m in calendario)
        {
            var inicio = DateOnly.ParseExact(m.GetProperty("periodo").GetString()! + "-01", "yyyy-MM-dd");
            var desde = inicio < Hoy ? Hoy : inicio;
            var rango = $"Desde={desde:yyyy-MM-dd}&{{0}}Hasta={inicio.AddMonths(1).AddDays(-1):yyyy-MM-dd}&pagado=false";
            m.GetProperty("caducan").GetInt32().Should().Be(await TotalBandejaAsync(gerente, "caducidad" + string.Format(rango, "caducidad"), ct), $"caducan {inicio:yyyy-MM}");
            m.GetProperty("prescriben").GetInt32().Should().Be(await TotalBandejaAsync(gerente, "prescripcion" + string.Format(rango, "prescripcion"), ct), $"prescriben {inicio:yyyy-MM}");
        }

        // Lo evitable: D02 y C35 cada uno con pagado=false.
        var evitables = operacion.GetProperty("evitables");
        evitables.GetProperty("soat").GetProperty("cantidad").GetInt32().Should().Be(2).And.Be(await TotalBandejaAsync(gerente, "codigoInfraccion=D02&pagado=false", ct));
        evitables.GetProperty("tecnicoMecanica").GetProperty("cantidad").GetInt32().Should().Be(1).And.Be(await TotalBandejaAsync(gerente, "codigoInfraccion=C35&pagado=false", ct));

        // Gestión comparte el record: los mismos campos nuevos.
        var gestion = (await gerente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/gestion", ct)).GetProperty("gestion").GetProperty("operacion");
        gestion.GetRawText().Should().Be(operacion.GetRawText());

        // Dinero del Inicio: la tarjeta «En cobro coactivo» es la de cobroCoactivo=true.
        var frentes = (await gerente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/dinero?partes=inicio", ct)).GetProperty("dinero").GetProperty("frentes");
        var coactivo = frentes.GetProperty("cobroCoactivo");
        (coactivo.GetProperty("cantidad").GetInt32(), coactivo.GetProperty("valor").GetDecimal()).Should().Be((1, 350000m));
        coactivo.GetProperty("cantidad").GetInt32().Should().Be(await TotalBandejaAsync(gerente, "cobroCoactivo=true", ct));
        var completo = (await gerente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/dinero", ct)).GetProperty("dinero");
        completo.GetProperty("frentes").GetProperty("cobroCoactivo").GetRawText().Should().Be(completo.GetProperty("cobroCoactivo").GetRawText(), "la misma cifra en las dos");
    }

    [Fact]
    public async Task Inicio_SinElModulo_NoViajanPesosNiElOrdenPorPesos()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (empresa, _) = await EscenarioAsync(ct);
        var gestora = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer]));
        var respuesta = await gestora.GetFromJsonAsync<JsonElement>($"{Base}/comparendos/operacion", ct);
        respuesta.GetProperty("datosAl").ValueKind.Should().Be(JsonValueKind.String, "la hora de actualización no es un peso");
        var operacion = respuesta.GetProperty("operacion");
        operacion.GetProperty("placasPorValor").GetArrayLength().Should().Be(0);
        operacion.GetProperty("calendario").EnumerateArray().Should().OnlyContain(m => m.GetProperty("valor").ValueKind == JsonValueKind.Null);
        operacion.GetProperty("calendario")[1].GetProperty("caducan").GetInt32().Should().Be(2, "las cantidades siguen");
    }
}
