using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Ingesta.Fuentes;
using Flit.Comparendos.Api.Modulos.Reportes;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Tests.Api;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;
using static Flit.Comparendos.Tests.Reportes.EscenarioGerente;

namespace Flit.Comparendos.Tests.Reportes;

/// <summary>
/// HU #14976 (Epic #14971): hallazgos, cartera y serie por fecha de infracción. Regla de oro: cada cifra con enlace a la
/// bandeja da el mismo número en la bandeja con esos parámetros.
/// </summary>
public sealed class GerenteResumenTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private static readonly DateOnly Hoy = new(2026, 10, 9);

    /// <summary>
    /// 70 comparendos en 12 placas: 10 impuestos en cada mes de junio a agosto y 40 en septiembre (el mes cerrado). Dos en
    /// cobro coactivo, tres D02 y un C35, tres con plazo en noviembre, cinco sin organismo, seis de agente, uno pagado y uno
    /// inactivo (estos dos cuentan en la serie, no en lo pendiente).
    /// </summary>
    private async Task<(Guid Empresa, HttpClient Cliente, Dictionary<string, Guid> Ids)> EscenarioAsync(CancellationToken ct)
    {
        api.Reloj.Hoy(Hoy);
        var empresa = await EmpresaAsync(api, reportes: true);
        var items = new List<ItemFuente>();
        var meses = new[] { (6, 10), (7, 10), (8, 10), (9, 40) };
        var i = 0;
        foreach (var (mes, n) in meses)
        {
            for (var k = 0; k < n; k++, i++)
            {
                items.Add(Item($"T-{i}", placa: $"PLA{i % 12:000}", fotomulta: i % 12 != 0, valor: 100000m + (i % 12 * 10000m))
                    with { FechaImposicion = new DateOnly(2026, mes, 1 + (k % 28)) });
            }
        }

        var ids = await IngresarAsync(api, empresa, [.. items]);
        async Task Poner(IEnumerable<int> numeros, Action<Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<Flit.Comparendos.Api.Persistence.Modelo.Comparendo>> set)
        {
            var lista = numeros.Select(n => ids[$"T{n}"]).ToList();
            await api.EnDbAsync(db => db.Comparendos.Where(c => lista.Contains(c.Id)).ExecuteUpdateAsync(set, ct));
        }

        await Poner([31, 32], u => u.SetProperty(c => c.EnCobroCoactivo, true));
        await Poner([33, 34, 35], u => u.SetProperty(c => c.CodigoInfraccion, "D02"));
        await Poner([36], u => u.SetProperty(c => c.CodigoInfraccion, "C35"));
        await Poner([37, 38], u => u.SetProperty(c => c.FechaCaducidad, new DateOnly(2026, 11, 15)));
        // T-37 además prescribe en noviembre: su valor cuenta una sola vez (REX).
        await Poner([37], u => u.SetProperty(c => c.FechaPrescripcion, new DateOnly(2026, 11, 25)));
        await Poner([39], u => u.SetProperty(c => c.FechaPrescripcion, new DateOnly(2026, 11, 20)));
        await Poner([40, 41, 42, 43, 44], u => u.SetProperty(c => c.OrganismoTransitoId, (Guid?)null));
        // Pagado pero todavía marcado en cobro coactivo: cuenta en la tarjeta de siempre (cobroCoactivo=true, sin pagado).
        await Poner([45], u => u.SetProperty(c => c.Pagado, true).SetProperty(c => c.EnCobroCoactivo, true));
        // El catálogo trae los nombres en MAYÚSCULAS (como el real): el del organismo de estos comparendos se deja así.
        var organismoId = await api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == ids["T0"]).Select(c => c.OrganismoTransitoId!.Value).SingleAsync(ct));
        await api.EnDbAsync(db => db.OrganismosTransito.Where(o => o.Id == organismoId)
            .ExecuteUpdateAsync(u => u.SetProperty(o => o.Nombre, "SECRETARÍA DISTRITAL DE MOVILIDAD DE BOGOTÁ"), ct));
        await Poner([46], u => u.SetProperty(c => c.Activo, false).SetProperty(c => c.InactivadoEn, DateTimeOffset.UtcNow)
            .SetProperty(c => c.MotivoInactivacion, Flit.Comparendos.Domain.Modelo.MotivoInactivacion.InactivadoOperador));
        return (empresa, api.Cliente(new UsuarioDePrueba(empresa, Operador)), ids);
    }

    private static string Query(JsonElement enlace) =>
        string.Join("&", enlace.GetProperty("query").EnumerateObject().Select(p => $"{p.Name}={Uri.EscapeDataString(p.Value.GetString()!)}"));

    [Fact]
    public async Task Hallazgos_CadaCifraEsLaDeLaBandeja_ConTextosYOrdenDelContrato()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (_, cliente, _) = await EscenarioAsync(ct);

        var hallazgos = (await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/gerente/hallazgos", ct)).GetProperty("hallazgos").EnumerateArray().ToList();
        hallazgos.Select(x => x.GetProperty("tipo").GetString()).Should().HaveCount(6).And.StartWith(["cobroCoactivo", "plazosProximoMes"], "primero los de riesgo")
            .And.BeEquivalentTo(["cobroCoactivo", "plazosProximoMes", "concentracion", "autoridadPrincipal", "tendencia", "evitables"]);
        hallazgos.Skip(2).Select(x => x.GetProperty("valor").GetDecimal()).Should().BeInDescendingOrder("luego por valor involucrado");
        var porTipo = hallazgos.ToDictionary(x => x.GetProperty("tipo").GetString()!);

        // Cifra = bandeja: en cantidad, la cifra misma; en porcentaje, la cantidad que dice el detalle.
        foreach (var h in hallazgos.Where(x => x.GetProperty("enlace").GetProperty("destino").GetString() == "bandeja"))
        {
            var tipo = h.GetProperty("tipo").GetString();
            var total = await TotalBandejaAsync(cliente, Query(h.GetProperty("enlace")), ct);
            switch (tipo)
            {
                case "autoridadPrincipal":
                    h.GetProperty("detalle").GetString().Should().EndWith($" en {total} comparendos.");
                    break;
                case "tendencia":
                    h.GetProperty("detalle").GetString().Should().StartWith($"{total} frente a");
                    break;
                default:
                    h.GetProperty("cifra").GetDecimal().Should().Be(total, tipo);
                    break;
            }
        }

        var coactivo = porTipo["cobroCoactivo"];
        (coactivo.GetProperty("cifra").GetDecimal(), coactivo.GetProperty("gravedad").GetString(), coactivo.GetProperty("titulo").GetString())
            .Should().Be((3m, "alerta", "comparendos están en cobro coactivo"));

        var plazos = porTipo["plazosProximoMes"];
        plazos.GetProperty("cifra").GetDecimal().Should().Be(4, "caducan + prescriben, la suma que muestra el calendario");
        plazos.GetProperty("titulo").GetString().Should().Be("cumplen plazo legal en noviembre de 2026");
        plazos.GetProperty("detalle").GetString().Should().StartWith("2 caducan y 2 prescriben · $ ");
        plazos.GetProperty("valor").GetDecimal().Should().Be(110000m + 120000m + 130000m, "T-37 caduca y prescribe en noviembre: su valor va una vez");
        plazos.GetProperty("enlace").GetProperty("ruta").GetString().Should().Be("/reportes/gestion");

        var autoridad = porTipo["autoridadPrincipal"];
        autoridad.GetProperty("unidad").GetString().Should().Be("porcentaje");
        autoridad.GetProperty("titulo").GetString().Should().Be("de la deuda está ante Secretaría Distrital de Movilidad de Bogotá",
            "el catálogo lo trae en MAYÚSCULAS y el texto va en nombre propio (S3)");
        var organismo = autoridad.GetProperty("enlace").GetProperty("query").GetProperty("organismos").GetString();
        Guid.TryParse(organismo, out _).Should().BeTrue("el enlace sigue con el id, no con el nombre");
        autoridad.GetProperty("cifra").GetDecimal().Should().BeInRange(80, 99, "0–100, sin los cinco sin organismo");

        var tendencia = porTipo["tendencia"];
        (tendencia.GetProperty("cifra").GetDecimal(), tendencia.GetProperty("gravedad").GetString(), tendencia.GetProperty("titulo").GetString())
            .Should().Be((300m, "alerta", "más infracciones en septiembre"));
        tendencia.GetProperty("detalle").GetString().Should().Be("40 frente a un promedio de 10 en junio, julio y agosto.");
        Query(tendencia.GetProperty("enlace")).Should().Be("imposicionDesde=2026-09-01&imposicionHasta=2026-09-30&activos=todos", "cuenta también lo pagado o inactivo");

        porTipo["evitables"].GetProperty("titulo").GetString().Should().Be("comparendos se podían evitar");
        porTipo["concentracion"].GetProperty("enlace").GetProperty("ruta").GetString().Should().Be("/reportes/vehiculos");

        // Nada de fuentes ni tecnología a la vista del cliente.
        (await cliente.GetStringAsync($"{Base}/reportes/gerente/hallazgos", ct)).Should().NotContainAny(["Simit", "Municipal", "prueba", "fuente"]);
    }

    [Fact]
    public async Task Tendencia_SoloConVeintePorCientoYTreintaComparendos_YTextosEnSingular()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        api.Reloj.Hoy(Hoy);

        async Task<List<JsonElement>> HallazgosDe(params (int Mes, int N)[] meses)
        {
            var empresa = await EmpresaAsync(api, reportes: true);
            var i = 0;
            var items = meses.SelectMany(m => Enumerable.Range(0, m.N).Select(_ => Item($"U-{i++}", placa: "UNO111") with { FechaImposicion = new DateOnly(2026, m.Mes, 10) })).ToArray();
            var ids = await IngresarAsync(api, empresa, items);
            await api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == ids["U0"]).ExecuteUpdateAsync(u => u.SetProperty(c => c.EnCobroCoactivo, true), ct));
            var cliente = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.ReportesVer, Permisos.BandejaVer]));
            return (await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/gerente/hallazgos", ct)).GetProperty("hallazgos").EnumerateArray().ToList();
        }

        // +7 %: no llega al umbral.
        (await HallazgosDe((6, 28), (7, 28), (8, 28), (9, 30))).Should().NotContain(x => x.GetProperty("tipo").GetString() == "tendencia");
        // +190 % pero con 29: no llega al mínimo.
        (await HallazgosDe((6, 10), (7, 10), (8, 10), (9, 29))).Should().NotContain(x => x.GetProperty("tipo").GetString() == "tendencia");
        // −40 %: baja, informativo; y un solo comparendo en coactivo va en singular.
        var baja = await HallazgosDe((6, 50), (7, 50), (8, 50), (9, 30));
        var tendencia = baja.Single(x => x.GetProperty("tipo").GetString() == "tendencia");
        (tendencia.GetProperty("cifra").GetDecimal(), tendencia.GetProperty("gravedad").GetString(), tendencia.GetProperty("titulo").GetString())
            .Should().Be((-40m, "info", "menos infracciones en septiembre"));
        baja.Single(x => x.GetProperty("tipo").GetString() == "cobroCoactivo").GetProperty("titulo").GetString().Should().Be("comparendo está en cobro coactivo");
        baja.Should().NotContain(x => x.GetProperty("tipo").GetString() == "concentracion", "con una sola placa el 10 % no dice nada");
    }

    [Fact]
    public async Task Cartera_CadaParteEsLaDeLaBandeja_YLaSerieCuentaTodoLoImpuesto()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (empresa, cliente, _) = await EscenarioAsync(ct);

        var cartera = await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/gerente/cartera", ct);
        var pendientes = cartera.GetProperty("pendientes").GetInt32();
        pendientes.Should().Be(68).And.Be(await TotalBandejaAsync(cliente, "pagado=false", ct), "sin el pagado ni el inactivo");
        cartera.GetProperty("vehiculos").GetInt32().Should().Be(12);
        foreach (var parte in new[] { "camara", "evitables", "coactivo" })
        {
            var p = cartera.GetProperty(parte);
            p.GetProperty("cantidad").GetInt32().Should().Be(await TotalBandejaAsync(cliente, Query(p.GetProperty("enlace")), ct), parte);
            if (parte == "coactivo")
                p.GetProperty("porcentaje").ValueKind.Should().Be(JsonValueKind.Null, "cuenta también lo pagado: no es parte de los pendientes");
            else
                p.GetProperty("porcentaje").GetDecimal().Should().Be(Math.Round((decimal)p.GetProperty("cantidad").GetInt32() / pendientes, 4), $"{parte}: 0–1 sobre los pendientes");
        }

        (cartera.GetProperty("evitables").GetProperty("cantidad").GetInt32(), cartera.GetProperty("coactivo").GetProperty("cantidad").GetInt32()).Should().Be((4, 3));

        // Cobro coactivo: un solo número en la cartera, el hallazgo y la tarjeta que ya existía en Dinero (REX).
        var hallazgoCoactivo = (await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/gerente/hallazgos", ct)).GetProperty("hallazgos").EnumerateArray()
            .Single(x => x.GetProperty("tipo").GetString() == "cobroCoactivo").GetProperty("cifra").GetDecimal();
        var dineroCoactivo = (await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/dinero", ct)).GetProperty("dinero").GetProperty("cobroCoactivo").GetProperty("cantidad").GetInt32();
        (cartera.GetProperty("coactivo").GetProperty("cantidad").GetInt32(), (int)hallazgoCoactivo, dineroCoactivo).Should().Be((3, 3, 3));
        var valor = await api.EnDbAsync(db => db.Comparendos.Where(c => c.TenantId == empresa && c.Activo && !c.Pagado).SumAsync(c => c.ValorTotal ?? 0, ct));
        cartera.GetProperty("promedioPorVehiculo").GetDecimal().Should().Be(Math.Round(valor / 12, 0, MidpointRounding.AwayFromZero));
        cartera.GetProperty("datosAl").ValueKind.Should().Be(JsonValueKind.String, "hubo una consulta exitosa a las fuentes");

        // Serie: 12 meses que terminan en el mes de «hasta», contando también lo pagado y lo inactivo.
        var meses = (await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/gerente/serie-infraccion?desde=2026-09-01&hasta=2026-09-30", ct))
            .GetProperty("meses").EnumerateArray().ToList();
        meses.Select(m => m.GetProperty("periodo").GetString()).Should().HaveCount(12).And.StartWith("2025-10").And.EndWith("2026-09");
        meses.Select(m => m.GetProperty("cantidad").GetInt32()).TakeLast(4).Should().Equal(10, 10, 10, 40);
        meses[^1].GetProperty("cantidad").GetInt32().Should().Be(await TotalBandejaAsync(cliente, "imposicionDesde=2026-09-01&imposicionHasta=2026-09-30&activos=todos", ct));

        // Otra empresa y sin el módulo: lo mismo que el resto de Reportes.
        var otra = api.Cliente(new UsuarioDePrueba(await EmpresaAsync(api, reportes: true), [Permisos.ReportesVer]));
        (await otra.GetFromJsonAsync<JsonElement>($"{Base}/reportes/gerente/cartera", ct)).GetProperty("pendientes").GetInt32().Should().Be(0);
        (await otra.GetAsync($"{Base}/reportes/gerente/hallazgos?empresa={empresa}", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var sinModulo = api.Cliente(new UsuarioDePrueba(await EmpresaAsync(api, reportes: false), [Permisos.ReportesVer]));
        foreach (var ruta in new[] { "hallazgos", "cartera", "serie-infraccion" })
            (await sinModulo.GetAsync($"{Base}/reportes/gerente/{ruta}", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden, ruta);
        (await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer])).GetAsync($"{Base}/reportes/gerente/cartera", ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden, "sin ReportesVer");
    }

    [Fact]
    public async Task ConNit_CadaCifraDeHallazgosYCarteraEsLaDeLaBandejaConEseNit()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (empresa, cliente, ids) = await EscenarioAsync(ct);
        var t0 = ids["T0"];
        var nit = await api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == t0).Select(c => c.IdentificacionMonitoreadaId!.Value).SingleAsync(ct));

        // Otro NIT de la misma empresa con dos en coactivo, un D02 y otro organismo vacío: sin el filtro, las cifras cambiarían.
        var otros = await IngresarAsync(api, empresa, Item("N-1", placa: "NIT001"), Item("N-2", placa: "NIT002"), Item("N-3", placa: "NIT003") with { CodigoInfraccion = "D02" });
        var coactivos = new[] { otros["N1"], otros["N2"] };
        await api.EnDbAsync(db => db.Comparendos.Where(c => coactivos.Contains(c.Id)).ExecuteUpdateAsync(u => u.SetProperty(c => c.EnCobroCoactivo, true), ct));

        var hallazgos = (await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/gerente/hallazgos?nit={nit}", ct)).GetProperty("hallazgos").EnumerateArray().ToList();
        hallazgos.Single(x => x.GetProperty("tipo").GetString() == "cobroCoactivo").GetProperty("cifra").GetDecimal().Should().Be(3, "solo los de este NIT");
        foreach (var h in hallazgos.Where(x => x.GetProperty("enlace").GetProperty("destino").GetString() == "bandeja"))
        {
            var tipo = h.GetProperty("tipo").GetString();
            var total = await TotalBandejaAsync(cliente, $"{Query(h.GetProperty("enlace"))}&nits={nit}", ct);
            switch (tipo)
            {
                case "autoridadPrincipal":
                    h.GetProperty("detalle").GetString().Should().EndWith($" en {total} comparendos.");
                    break;
                case "tendencia":
                    h.GetProperty("detalle").GetString().Should().StartWith($"{total} frente a");
                    break;
                default:
                    h.GetProperty("cifra").GetDecimal().Should().Be(total, $"{tipo} con nit");
                    break;
            }
        }

        var cartera = await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/gerente/cartera?nit={nit}", ct);
        cartera.GetProperty("pendientes").GetInt32().Should().Be(68).And.Be(await TotalBandejaAsync(cliente, $"pagado=false&nits={nit}", ct));
        foreach (var parte in new[] { "camara", "evitables", "coactivo" })
        {
            var p = cartera.GetProperty(parte);
            p.GetProperty("cantidad").GetInt32().Should().Be(await TotalBandejaAsync(cliente, $"{Query(p.GetProperty("enlace"))}&nits={nit}", ct), $"{parte} con nit");
        }

        (await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/gerente/cartera", ct)).GetProperty("pendientes").GetInt32().Should().Be(71, "sin nit entran los tres del otro");
    }

    [Theory]
    [InlineData(880000, "$ 880.000")]
    [InlineData(126200000, "$ 126,2 M")]
    [InlineData(999950000, "$ 1 mil M")]
    [InlineData(3900000000, "$ 3,9 mil M")]
    public void Pesos_SonLosMismosDelFrontend(decimal valor, string texto) => ServicioReportes.Pesos(valor).Should().Be(texto);
}
