using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Reportes;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.Api;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;
using static Flit.Comparendos.Tests.Reportes.EscenarioGerente;

namespace Flit.Comparendos.Tests.Reportes;

/// <summary>HU #14983 (Epic #14971): placas por valor, ficha de la placa y conductores reincidentes.</summary>
public sealed class GerenteVehiculosTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private const string Anio = "desde=2026-01-01&hasta=2026-10-09";

    /// <summary>
    /// AAA111: V-1 (con DP favorable), V-2 (impuesto en enero), V-3 pagado, V-4 inactivo, V-5 en cobro coactivo. BBB222:
    /// V-6 por 3 M. CCC333: V-7. Más 22 placas de 50.000 para la segunda página. Conductores: Juan (CC) en V-1, V-2 y V-6;
    /// Diana (CC) en V-3 y V-4; el mismo número de Juan como CE en V-5; un documento corto en V-7.
    /// </summary>
    private async Task<(Guid Empresa, HttpClient Cliente, Dictionary<string, Guid> Ids)> EscenarioAsync(CancellationToken ct)
    {
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        var (empresa, cliente, da) = await EmpresaConDpAsync(api, ct);
        var items = new List<Flit.Comparendos.Api.Modulos.Ingesta.Fuentes.ItemFuente>
        {
            Item("V-1", placa: "AAA111", valor: 600000m), Item("V-2", placa: "AAA111", valor: 700000m) with { FechaImposicion = new DateOnly(2026, 1, 15) },
            Item("V-3", placa: "AAA111", valor: 800000m), Item("V-4", placa: "AAA111", valor: 900000m), Item("V-5", placa: "AAA111", valor: 1000000m),
            Item("V-6", placa: "BBB222", valor: 3000000m) with { CodigoInfraccion = "D02" }, Item("V-7", placa: "CCC333", valor: 100000m),
        };
        items.AddRange(Enumerable.Range(1, 22).Select(i => Item($"P-{i}", placa: $"PLA{i:000}", valor: 50000m)));
        var ids = await IngresarAsync(api, empresa, [.. items]);
        var (v3, v4, v5) = (ids["V3"], ids["V4"], ids["V5"]);
        await api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == v3).ExecuteUpdateAsync(u => u.SetProperty(c => c.Pagado, true), ct));
        await api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == v4).ExecuteUpdateAsync(u => u.SetProperty(c => c.Activo, false)
            .SetProperty(c => c.InactivadoEn, DateTimeOffset.UtcNow).SetProperty(c => c.MotivoInactivacion, MotivoInactivacion.InactivadoOperador), ct));
        await api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == v5).ExecuteUpdateAsync(u => u.SetProperty(c => c.EnCobroCoactivo, true), ct));
        await DpAsync(cliente, ids["V1"], da, "Favorable", "2026-10-09", ct);

        foreach (var n in new[] { "V1", "V2", "V6" })
            await ConductorAsync(api, empresa, ids[n], TipoDocumento.CC, "79123456", "JUAN PÉREZ ROJAS");
        foreach (var n in new[] { "V3", "V4" })
            await ConductorAsync(api, empresa, ids[n], TipoDocumento.CC, "52987654", "diana maria gomez");
        await ConductorAsync(api, empresa, ids["V5"], TipoDocumento.CE, "79123456", "OTRA PERSONA");
        await ConductorAsync(api, empresa, ids["V7"], TipoDocumento.CC, "1012", "CORTO");
        return (empresa, cliente, ids);
    }

    [Fact]
    public async Task Vehiculos_PorValorPaginado_YCadaCantidadEsLaDeLaBandeja()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (_, cliente, _) = await EscenarioAsync(ct);

        var p1 = await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/vehiculos", ct);
        (p1.GetProperty("total").GetInt32(), p1.GetProperty("pagina").GetInt32(), p1.GetProperty("placas").GetArrayLength()).Should().Be((25, 1, 20));
        var placas = p1.GetProperty("placas").EnumerateArray().ToList();
        placas.Take(3).Select(p => (p.GetProperty("placa").GetString(), p.GetProperty("cantidad").GetInt32(), p.GetProperty("valor").GetDecimal()))
            .Should().Equal(("BBB222", 1, 3000000m), ("AAA111", 3, 2300000m), ("CCC333", 1, 100000m));
        foreach (var p in placas.Take(4))
            p.GetProperty("cantidad").GetInt32().Should().Be(await TotalBandejaAsync(cliente, $"placas={p.GetProperty("placa").GetString()}&pagado=false", ct));

        var p2 = await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/vehiculos?pagina=2", ct);
        (p2.GetProperty("pagina").GetInt32(), p2.GetProperty("placas").GetArrayLength()).Should().Be((2, 5));
        (await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/vehiculos?pagina=0", ct)).GetProperty("pagina").GetInt32().Should().Be(1);
        // Página enorme: tope, no un 500 por desborde (REX).
        var enorme = await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/vehiculos?pagina={int.MaxValue}", ct);
        (enorme.GetProperty("pagina").GetInt32(), enorme.GetProperty("placas").GetArrayLength()).Should().Be((ServicioReportes.PaginaMaxima, 0));
        (await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/vehiculos/AAA111?pagina={int.MaxValue}", ct)).GetProperty("pagina").GetInt32().Should().Be(ServicioReportes.PaginaMaxima);

        // «Todas las empresas» (SuperAdmin): la misma placa en dos empresas son dos filas, nunca una sumada (REX).
        var otra = await EmpresaAsync(api, reportes: true);
        await IngresarAsync(api, otra, Item("Y-1", placa: "BBB222", valor: 3000000m));
        var todas = (await Super(api).GetFromJsonAsync<JsonElement>($"{Base}/reportes/vehiculos", ct)).GetProperty("placas").EnumerateArray()
            .Where(p => p.GetProperty("placa").GetString() == "BBB222").ToList();
        todas.Should().HaveCountGreaterThanOrEqualTo(2).And.OnlyContain(p => p.GetProperty("cantidad").GetInt32() == 1);
        todas.Select(p => p.GetProperty("empresaId").GetGuid()).Should().OnlyHaveUniqueItems("cada fila dice de qué empresa es")
            .And.Contain(otra);
        todas.Should().OnlyContain(p => p.GetProperty("empresa").ValueKind == JsonValueKind.String);
        placas.Should().OnlyContain(p => p.GetProperty("empresaId").ValueKind == JsonValueKind.Null && p.GetProperty("empresa").ValueKind == JsonValueKind.Null,
            "con una empresa no hace falta");

        // Paginación con «todas»: recorrer todas las páginas no repite ni pierde filas (orden total con la empresa al final).
        var primera = await Super(api).GetFromJsonAsync<JsonElement>($"{Base}/reportes/vehiculos", ct);
        var totalTodas = primera.GetProperty("total").GetInt32();
        var vistas = new List<(string?, Guid)>();
        for (var pagina = 1; pagina <= (totalTodas + 19) / 20; pagina++)
        {
            vistas.AddRange((await Super(api).GetFromJsonAsync<JsonElement>($"{Base}/reportes/vehiculos?pagina={pagina}", ct)).GetProperty("placas").EnumerateArray()
                .Select(p => (p.GetProperty("placa").GetString(), p.GetProperty("empresaId").GetGuid())));
        }

        vistas.Should().HaveCount(totalTodas).And.OnlyHaveUniqueItems();

        // Con periodo: lo impuesto en él (V-2, de enero), y la cantidad es la de la bandeja con ese periodo.
        var enero = (await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/vehiculos?desde=2026-01-01&hasta=2026-01-31", ct)).GetProperty("placas").EnumerateArray().ToList();
        enero.Select(p => (p.GetProperty("placa").GetString(), p.GetProperty("cantidad").GetInt32())).Should().Equal([("AAA111", 1)]);
        enero[0].GetProperty("cantidad").GetInt32().Should().Be(await TotalBandejaAsync(cliente, "placas=AAA111&pagado=false&imposicionDesde=2026-01-01&imposicionHasta=2026-01-31", ct));
    }

    [Fact]
    public async Task Ficha_HistoriaCompletaDeLaPlaca_404SiNoEsDelAlcance()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (empresa, cliente, _) = await EscenarioAsync(ct);

        var f = await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/vehiculos/aaa-111", ct);
        f.GetProperty("placa").GetString().Should().Be("AAA111");
        (f.GetProperty("pendientes").GetProperty("cantidad").GetInt32(), f.GetProperty("pendientes").GetProperty("valor").GetDecimal()).Should().Be((3, 2300000m));
        (f.GetProperty("resueltos").GetInt32(), f.GetProperty("conDp").GetInt32(), f.GetProperty("favorables").GetInt32(), f.GetProperty("organismos").GetInt32()).Should().Be((2, 1, 1, 1));
        (f.GetProperty("coactivo").GetProperty("cantidad").GetInt32(), f.GetProperty("coactivo").GetProperty("valor").GetDecimal()).Should().Be((1, 1000000m));
        (f.GetProperty("primera").GetString(), f.GetProperty("ultima").GetString()).Should().Be(("2026-01-15", "2026-09-28"));
        f.GetProperty("total").GetInt32().Should().Be(5).And.Be(await TotalBandejaAsync(cliente, "placas=AAA111&activos=todos", ct), "el enlace «Abrir en la bandeja»");
        f.GetProperty("pendientes").GetProperty("cantidad").GetInt32().Should().Be(await TotalBandejaAsync(cliente, "placas=AAA111&pagado=false", ct));
        f.GetProperty("coactivo").GetProperty("cantidad").GetInt32().Should().Be(await TotalBandejaAsync(cliente, "placas=AAA111&cobroCoactivo=true", ct));
        var estados = f.GetProperty("comparendos").EnumerateArray().ToDictionary(c => c.GetProperty("numero").GetString()!, c => c.GetProperty("estadoLegal").GetString());
        (estados["V-3"], estados["V-4"]).Should().Be(("Pagado", "Inactivo"));
        estados.Keys.Last().Should().Be("V-2", "de la infracción más reciente a la más antigua");

        (await cliente.GetAsync($"{Base}/reportes/vehiculos/ZZZ999", ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var otra = await EmpresaAsync(api, reportes: true);
        await IngresarAsync(api, otra, Item("W-1", placa: "WWW999"));
        (await cliente.GetAsync($"{Base}/reportes/vehiculos/WWW999", ct)).StatusCode.Should().Be(HttpStatusCode.NotFound, "una placa de otra empresa es como una que no existe");
        (await Super(api).GetAsync($"{Base}/reportes/vehiculos/AAA111", ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest, "el SuperAdmin elige empresa (JULES)");
        (await Super(api).GetAsync($"{Base}/reportes/vehiculos/AAA111?empresa={empresa}", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Conductores_EnmascaradosYCifraDeLaBandeja_SinCruzarEmpresas()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (empresa, cliente, ids) = await EscenarioAsync(ct);

        // Otra empresa con el mismo Juan: no suma aquí.
        var otra = await EmpresaAsync(api, reportes: true);
        var ajenos = await IngresarAsync(api, otra, Item("X-1", placa: "XXX111"), Item("X-2", placa: "XXX111"));
        foreach (var id in ajenos.Values)
            await ConductorAsync(api, otra, id, TipoDocumento.CC, "79123456", "JUAN PÉREZ ROJAS");

        var texto = await cliente.GetStringAsync($"{Base}/reportes/conductores?{Anio}", ct);
        texto.Should().NotContainAny(["79123456", "52987654", "PÉREZ", "ROJAS", "maria", "gomez"], "ni el documento ni el nombre completo salen en el ranking");
        var r = JsonDocument.Parse(texto).RootElement;
        r.GetProperty("sinConductor").GetInt32().Should().Be(22);
        var conductores = r.GetProperty("conductores").EnumerateArray().ToList();
        conductores.Select(c => (c.GetProperty("tipoDocumento").GetString(), c.GetProperty("documentoEnmascarado").GetString(), c.GetProperty("nombreCorto").GetString(),
                c.GetProperty("cantidad").GetInt32(), c.GetProperty("valor").GetDecimal(), c.GetProperty("codigoFrecuente").GetString()))
            .Should().Equal(("CC", "···3456", "Juan P. R.", 3, 4300000m, "C29"), ("CC", "···7654", "Diana M. G.", 2, 1700000m, "C29"));

        // Ref abre la bandeja con el mismo número (todo lo impuesto en el periodo, también lo pagado o inactivo).
        foreach (var c in conductores)
        {
            (await TotalBandejaAsync(cliente, $"mismoConductorQue={c.GetProperty("ref").GetGuid()}&activos=todos&imposicionDesde=2026-01-01&imposicionHasta=2026-10-09", ct))
                .Should().Be(c.GetProperty("cantidad").GetInt32());
        }

        // Solo el periodo: en octubre nadie repite.
        (await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/conductores", ct)).GetProperty("conductores").GetArrayLength().Should().Be(0);
        (await Super(api).GetAsync($"{Base}/reportes/conductores?{Anio}", ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest, "el SuperAdmin elige empresa (JULES)");
        (await Super(api).GetFromJsonAsync<JsonElement>($"{Base}/reportes/conductores?{Anio}&empresa={empresa}", ct)).GetProperty("conductores").GetArrayLength().Should().Be(2);
    }

    [Theory]
    [InlineData("79123456", "···3456")]
    [InlineData("1012", "···")]
    [InlineData(null, "···")]
    public void Enmascarar_SoloLosCuatroUltimos(string? numero, string esperado) => ServicioReportes.Enmascarar(numero).Should().Be(esperado);

    [Theory]
    [InlineData("JUAN PÉREZ ROJAS", "Juan P. R.")]
    [InlineData("  diana   maria gomez ", "Diana M. G.")]
    [InlineData("ÁLVARO", "Álvaro")]
    [InlineData("", "Sin nombre")]
    public void NombreCorto_PrimerNombreEIniciales(string nombre, string esperado) => ServicioReportes.NombreCorto(nombre).Should().Be(esperado);
}
