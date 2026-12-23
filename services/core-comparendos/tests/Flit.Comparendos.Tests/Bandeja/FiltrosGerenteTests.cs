using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.Api;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;
using static Flit.Comparendos.Tests.Reportes.EscenarioGerente;

namespace Flit.Comparendos.Tests.Bandeja;

/// <summary>
/// HU #14975 (Epic #14971): los filtros de la bandeja que abren las cifras de la reportería del gerente. Cada uno se prueba
/// en la lista, en los contadores y en el Excel; mismoConductorQue además con referencias de otra empresa y sin documento.
/// </summary>
public sealed class FiltrosGerenteTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    /// <summary>
    /// G-1 cámara C29, G-2 sin dato de cámara C29, G-3 agente D02, G-4 agente c35 (minúsculas en la fuente) y G-5 cámara C29.
    /// G-1 con DP favorable, G-2 con DP desfavorable. Fechas de caducidad y prescripción puestas a mano.
    /// </summary>
    private async Task<(Guid Empresa, HttpClient Cliente, Dictionary<string, Guid> Ids)> EscenarioAsync(CancellationToken ct)
    {
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        var (empresa, cliente, da) = await EmpresaConDpAsync(api, ct);
        var ids = await IngresarAsync(api, empresa,
            Item("G-1", placa: "AAA111"),
            Item("G-2", placa: "AAA111"),
            Item("G-3", placa: "BBB222", fotomulta: false) with { CodigoInfraccion = "D02" },
            Item("G-4", placa: "BBB222", fotomulta: false) with { CodigoInfraccion = "c35 " },
            Item("G-5", placa: "CCC333"));
        await api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == ids["G2"]).ExecuteUpdateAsync(u => u.SetProperty(c => c.EsFotomulta, (bool?)null), ct));
        foreach (var (numero, caducidad, prescripcion) in new[]
                 {
                     ("G1", new DateOnly(2027, 1, 10), new DateOnly(2029, 1, 10)), ("G2", new DateOnly(2027, 1, 31), new DateOnly(2029, 2, 1)),
                     ("G3", new DateOnly(2027, 2, 1), new DateOnly(2029, 1, 31)), ("G4", new DateOnly(2027, 3, 5), new DateOnly(2029, 3, 5)),
                     ("G5", new DateOnly(2026, 12, 31), new DateOnly(2028, 12, 31)),
                 })
        {
            await api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == ids[numero])
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.FechaCaducidad, caducidad).SetProperty(c => c.FechaPrescripcion, prescripcion), ct));
        }

        await DpAsync(api, cliente, ids["G1"], da, "Favorable", "2026-10-09", ct);
        await DpAsync(api, cliente, ids["G2"], da, "Desfavorable", "2026-10-09", ct);
        return (empresa, cliente, ids);
    }

    private static async Task<List<Guid>> FilasAsync(HttpClient cliente, string query, CancellationToken ct) =>
        (await cliente.GetFromJsonAsync<JsonElement>($"{Base}/comparendos?{query}&tamano=200", ct)).GetProperty("items").EnumerateArray()
            .Select(f => f.GetProperty("id").GetGuid()).ToList();

    [Fact]
    public async Task CadaFiltroNuevo_DejaSoloLosQueCumplen_YLosContadoresYElExcelLoRespetan()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (_, cliente, ids) = await EscenarioAsync(ct);
        Guid[] Ids(params string[] numeros) => [.. numeros.Select(n => ids[n])];

        var casos = new (string Query, Guid[] Esperados, string Porque)[]
        {
            ("fotomulta=true", Ids("G1", "G2", "G5"), "sin dato de cámara cuenta como cámara, igual que la fila"),
            ("fotomulta=false", Ids("G3", "G4"), "solo los de agente"),
            ("codigoInfraccion=D02,C35", Ids("G3", "G4"), "códigos exactos, sin importar mayúsculas ni espacios de la fuente"),
            ("codigoInfraccion=d02", Ids("G3"), "el código pedido en minúsculas también"),
            ("codigoInfraccion=C2", [], "no por parte"),
            ("caducidadDesde=2027-01-01&caducidadHasta=2027-01-31", Ids("G1", "G2"), "rango cerrado de caducidad"),
            ("prescripcionDesde=2029-01-31&prescripcionHasta=2029-02-01", Ids("G2", "G3"), "rango cerrado de prescripción"),
            ("prescripcionHasta=2028-12-31", Ids("G5"), "solo el tope"),
            ("tipologia=DA", Ids("G1", "G2"), "los que tienen DP con esa tipología"),
            ("tipologia=da", Ids("G1", "G2"), "el código en minúsculas"),
            ("tipologia=XX", [], "una tipología que nadie usó"),
            ("sinDpFavorable=true", Ids("G2", "G3", "G4", "G5"), "fuera el del DP respondido favorable"),
            ("sinDpFavorable=false", Ids("G1"), "solo el del DP favorable"),
            ("fotomulta=true&sinDpFavorable=true&caducidadHasta=2027-01-31", Ids("G2", "G5"), "se combinan con AND"),
        };

        foreach (var (query, esperados, porque) in casos)
        {
            (await FilasAsync(cliente, query, ct)).Should().BeEquivalentTo(esperados, $"{query}: {porque}");
            (await TotalBandejaAsync(cliente, query, ct)).Should().Be(esperados.Length, query);
            (await cliente.GetFromJsonAsync<JsonElement>($"{Base}/comparendos/contadores?{query}", ct)).GetProperty("total").GetInt32()
                .Should().Be(esperados.Length, $"contadores con {query}");
        }

        // El Excel aplica los mismos filtros: encabezado más una fila por comparendo.
        var excel = await cliente.GetAsync($"{Base}/comparendos/excel?codigoInfraccion=D02,C35&orden=numero&columnas=numero", ct);
        excel.EnsureSuccessStatusCode();
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(await excel.Content.ReadAsByteArrayAsync(ct)));
        await using var hoja = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var xml = System.Xml.Linq.XDocument.Load(hoja);
        System.Xml.Linq.XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        xml.Descendants(ns + "row").Skip(1).Select(r => r.Value).Should().Equal("G-3", "G-4");
    }

    [Fact]
    public async Task MismoConductorQue_TraeLosDelMismoDocumento_SoloDeLaMismaEmpresa()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (empresa, cliente, ids) = await EscenarioAsync(ct);
        await ConductorAsync(api, empresa, ids["G1"], TipoDocumento.CC, "79123456", "Juan Pérez Rojas");
        await ConductorAsync(api, empresa, ids["G3"], TipoDocumento.CC, "79123456", "Juan Pérez Rojas");
        await ConductorAsync(api, empresa, ids["G4"], TipoDocumento.CE, "79123456", "Otro con el mismo número");
        await ConductorAsync(api, empresa, ids["G5"], TipoDocumento.CC, null, "Documento pendiente");

        (await FilasAsync(cliente, $"mismoConductorQue={ids["G3"]}", ct)).Should().BeEquivalentTo(new[] { ids["G1"], ids["G3"] }, "mismo tipo y número; CE con el mismo número es otra persona");
        (await FilasAsync(cliente, $"mismoConductorQue={ids["G4"]}", ct)).Should().Equal([ids["G4"]]);
        (await FilasAsync(cliente, $"mismoConductorQue={ids["G5"]}", ct)).Should().BeEmpty("sin número de documento no hay conductor que comparar");
        (await FilasAsync(cliente, $"mismoConductorQue={ids["G2"]}", ct)).Should().BeEmpty("sin contraventor");
        (await FilasAsync(cliente, $"mismoConductorQue={Guid.NewGuid()}", ct)).Should().BeEmpty("un id que no existe");
        (await cliente.GetFromJsonAsync<JsonElement>($"{Base}/comparendos/contadores?mismoConductorQue={ids["G1"]}", ct)).GetProperty("total").GetInt32().Should().Be(2);

        // Otra empresa con el MISMO conductor: ninguna referencia cruza la frontera, en ningún sentido (JULES).
        var otra = await EmpresaAsync(api, reportes: true);
        var ajenos = await IngresarAsync(api, otra, Item("H-1", placa: "ZZZ999"));
        await ConductorAsync(api, otra, ajenos["H1"], TipoDocumento.CC, "79123456", "Juan Pérez Rojas");
        var ajena = api.Cliente(new UsuarioDePrueba(otra, [Permisos.BandejaVer]));
        (await FilasAsync(ajena, $"mismoConductorQue={ids["G1"]}", ct)).Should().BeEmpty("la referencia es de otra empresa: mismo resultado que un id inexistente");
        (await FilasAsync(cliente, $"mismoConductorQue={ajenos["H1"]}", ct)).Should().BeEmpty("al revés tampoco");
        (await FilasAsync(ajena, $"mismoConductorQue={ajenos["H1"]}", ct)).Should().Equal([ajenos["H1"]]);

        // El SuperAdmin (la bandeja le pide empresa): con la de la referencia, sus dos; con la otra, nada aunque el conductor coincida.
        (await FilasAsync(Super(api), $"empresa={empresa}&mismoConductorQue={ids["G1"]}", ct)).Should().BeEquivalentTo(new[] { ids["G1"], ids["G3"] });
        (await FilasAsync(Super(api), $"empresa={otra}&mismoConductorQue={ids["G1"]}", ct)).Should().BeEmpty();

        // El documento no viaja en la respuesta de la bandeja (solo el nombre, como hoy).
        (await cliente.GetStringAsync($"{Base}/comparendos?mismoConductorQue={ids["G1"]}", ct)).Should().NotContain("79123456");
    }
}
