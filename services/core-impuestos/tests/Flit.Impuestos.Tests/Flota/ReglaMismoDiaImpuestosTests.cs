using Flit.Impuestos.Api.Modulos.Liquidaciones;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Domain.Liquidaciones;
using Flit.Impuestos.Tests.Api;
using Flit.Impuestos.Tests.Resultados;
using FluentAssertions;
using Xunit;
using E = Flit.Impuestos.Tests.Flota.EjecucionesPlacaTests;
using R = Flit.Impuestos.Tests.Resultados.EntornoResultados;

namespace Flit.Impuestos.Tests.Flota;

/// <summary>
/// HU #14959 (B4, D10.2: «déjala igual en los dos módulos, como en Diagnóstico») — la carga automática omite la placa solo si la
/// ÚLTIMA liquidación del día (America/Bogota) de esa placa en la compañía quedó en paz y salvo, sin obligación o sigue en curso;
/// con deuda o en error se vuelve a liquidar. Una ejecución omitida no cuenta como liquidación. La manual nunca se omite. Lo que
/// liquida una compañía no omite la placa de otra.
/// </summary>
/// <example>
/// <code>
/// var items = await ServicioHistorialPlaca.MaterializarAsync(db, empresa, lote, [(1, "ABC123")], manual: false, ahora, ct);
/// items[0].ErrorMensaje; // "Omitida: ya hay una liquidación en curso de esta placa hoy"
/// </code>
/// </example>
public sealed class ReglaMismoDiaImpuestosTests
{
    public const string LiteralEnCurso = "Omitida: ya hay una liquidación en curso de esta placa hoy";
    public const string LiteralPazYSalvo = "Omitida: esta placa ya quedó en paz y salvo hoy";
    public const string LiteralSinObligacion = "Omitida: esta placa ya se consultó hoy y no tiene obligación en el departamento";

    /// <summary>09:05 en Bogotá del 10/12/2026.</summary>
    private static readonly DateTimeOffset Ahora = new(2026, 12, 10, 14, 5, 0, TimeSpan.Zero);

    [Fact]
    public async Task Decide_por_la_ultima_liquidacion_del_dia_de_cada_placa()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Ahora));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        var nueve = new DateTimeOffset(2026, 12, 10, 14, 0, 0, TimeSpan.Zero);
        await E.SembrarAsync(api, empresa, "CUR001", ct, new E.Ejecucion(nueve, EstadoItem.ConsultandoRunt, Resultado: null, Total: null));
        await E.SembrarAsync(api, empresa, "ERR001", ct, new E.Ejecucion(nueve, EstadoItem.Error, Resultado: null, Total: null));
        await E.SembrarAsync(api, empresa, "DEU001", ct, new E.Ejecucion(nueve, Resultado: "con_deuda"));
        await E.SembrarAsync(api, empresa, "PYS001", ct, new E.Ejecucion(nueve, Resultado: "paz_y_salvo", Total: 0m));
        await E.SembrarAsync(api, empresa, "SOB001", ct, new E.Ejecucion(nueve, Resultado: "sin_obligacion", Total: 0m));
        // La última manda: paz y salvo a las 08:00 y con deuda a las 09:00 ⇒ se liquida; al revés ⇒ se omite.
        await E.SembrarAsync(api, empresa, "ULT001", ct,
            new E.Ejecucion(nueve.AddHours(-1), Resultado: "paz_y_salvo", Total: 0m), new E.Ejecucion(nueve, Resultado: "con_deuda"));
        await E.SembrarAsync(api, empresa, "ULT002", ct,
            new E.Ejecucion(nueve.AddHours(-1), Resultado: "con_deuda"), new E.Ejecucion(nueve, Resultado: "paz_y_salvo", Total: 0m));
        // Una omitida posterior no cuenta como liquidación.
        await E.SembrarAsync(api, empresa, "OMI001", ct,
            new E.Ejecucion(nueve.AddHours(-1), Resultado: "paz_y_salvo", Total: 0m), new E.Ejecucion(nueve, EstadoItem.Omitida, Resultado: null, Total: null));

        var items = await MaterializarAsync(api, empresa, Ahora, manual: false, ct,
            "CUR001", "ERR001", "DEU001", "PYS001", "SOB001", "ULT001", "ULT002", "OMI001");

        Omitida(items, "CUR001").Should().Be(LiteralEnCurso);
        Omitida(items, "ERR001").Should().BeNull("la de hoy falló: se liquida");
        Omitida(items, "DEU001").Should().BeNull("quedó con deuda: se vuelve a consultar");
        Omitida(items, "PYS001").Should().Be(LiteralPazYSalvo);
        Omitida(items, "SOB001").Should().Be(LiteralSinObligacion);
        Omitida(items, "ULT001").Should().BeNull();
        Omitida(items, "ULT002").Should().Be(LiteralPazYSalvo);
        Omitida(items, "OMI001").Should().Be(LiteralPazYSalvo);
    }

    [Fact]
    public async Task El_corte_de_dia_es_el_de_Bogota()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Ahora));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        var lasOnce59 = new DateTimeOffset(2026, 12, 11, 4, 59, 0, TimeSpan.Zero); // 23:59 del 10/12 en Bogotá
        await E.SembrarAsync(api, empresa, "ABC123", ct, new E.Ejecucion(lasOnce59, Resultado: "paz_y_salvo", Total: 0m));

        var antes = await MaterializarAsync(api, empresa, lasOnce59.AddSeconds(30), manual: false, ct, "ABC123");
        var despues = await MaterializarAsync(api, empresa, lasOnce59.AddMinutes(2), manual: false, ct, "ABC123"); // 00:01 del 11/12

        Omitida(antes, "ABC123").Should().Be(LiteralPazYSalvo);
        Omitida(despues, "ABC123").Should().BeNull("es otro día en Bogotá");
    }

    [Fact]
    public async Task Lo_de_una_compania_no_omite_la_placa_de_otra_y_la_manual_no_se_omite()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Ahora));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        await E.SembrarAsync(api, a, "ABC123", ct, new E.Ejecucion(Ahora.AddMinutes(-5), Resultado: "paz_y_salvo", Total: 0m));

        var deB = await MaterializarAsync(api, b, Ahora, manual: false, ct, "ABC123");
        var manualA = await MaterializarAsync(api, a, Ahora, manual: true, ct, "ABC123");

        Omitida(deB, "ABC123").Should().BeNull("la compañía B no ve lo de A");
        Omitida(manualA, "ABC123").Should().BeNull("la manual siempre consulta");
    }

    [Fact]
    public async Task Sin_obligacion_se_guarda_completo_en_el_item_y_omite_la_carga_del_dia()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Ahora));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, item) = await EjecucionesCompletasTests.SembrarEnviadoAsync(api, "c-1", ct);

        await R.AplicarAsync(api, empresa, item, R.Consulta("c-1", resultStatus: "sin_obligacion", totalToPay: "0"), ct);

        (await R.ItemAsync(api, empresa, item, ct)).ResultadoStatus.Should().Be("sin_obligacion", "varchar(12) lo cortaba en «sin_obligaci»");
        var otra = await MaterializarAsync(api, empresa, Ahora, manual: false, ct, "ABC123");
        Omitida(otra, "ABC123").Should().Be(LiteralSinObligacion);
    }

    private static string? Omitida(IReadOnlyList<LiquidacionItem> items, string placa)
    {
        var item = items.Single(i => i.Placa == placa);
        return item.Estado == EstadoItem.Omitida ? item.ErrorMensaje : null;
    }

    private static async Task<IReadOnlyList<LiquidacionItem>> MaterializarAsync(
        ApiDePrueba api, Guid empresa, DateTimeOffset ahora, bool manual, CancellationToken ct, params string[] placas)
    {
        await using var db = api.Contexto(empresa);
        var lote = new Liquidacion
        {
            TenantId = empresa,
            Tipo = TipoLiquidacion.Masiva,
            Estado = EstadoLote.EnProceso,
            NombreArchivo = "flota.xlsx",
            CreadaPor = Guid.NewGuid(),
            CreadaEn = ahora,
        };
        db.Add(lote);
        var items = await ServicioHistorialPlaca.MaterializarAsync(
            db, empresa, lote.Id, [.. placas.Select((p, i) => ((int?)(i + 1), p))], manual, ahora, ct);
        await db.SaveChangesAsync(ct);
        return items;
    }
}
