using Flit.Impuestos.Api.Modulos.Alertas;
using Flit.Impuestos.Tests.Flota;
using Flit.Impuestos.Tests.Libro;
using Flit.Impuestos.Tests.Resultados;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Impuestos.Tests.Alertas;

/// <summary>
/// HU #14959 (G7, D17) — reliquidación programada después del vencimiento: opt-in por compañía (apagada por defecto); cada N días crea
/// una ejecución LIQUIDAR_AHORA para las placas con obligaciones ABIERTAS cuya fecha límite ya pasó; sin <c>dueDate</c> no entran.
/// </summary>
/// <example>
/// <code>
/// var placas = await scope.ServiceProvider.GetRequiredService&lt;ReliquidacionProgramada&gt;().EjecutarAsync(empresa, ahora, ct);
/// </code>
/// </example>
public sealed class ReliquidacionProgramadaTests
{
    [Fact]
    public async Task G7_activada_reliquida_las_vencidas_cada_N_dias_y_sin_fecha_limite_no_entra()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "RLQ001", "RLQ002", "RLQ003");
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-5));
        await EntornoLibro.ObligacionAsync(flota, 0, 2026, ct, o => o.VencimientoRecibo = hoy.AddDays(-3));
        await EntornoLibro.ObligacionAsync(flota, 1, 2026, ct, o => o.VencimientoRecibo = null);
        await EntornoLibro.ObligacionAsync(flota, 2, 2026, ct, o => o.VencimientoRecibo = hoy.AddDays(10));
        await SqlFlota.EjecutarAsync(api, "UPDATE impuestos.configuracion_empresa SET reliquidacion_activa = true, reliquidacion_frecuencia_dias = 7 WHERE tenant_id = @t", ct, ("t", flota.Empresa));

        var primera = await EjecutarAsync(api, flota.Empresa, DateTimeOffset.UtcNow, ct);
        var mismaSemana = await EjecutarAsync(api, flota.Empresa, DateTimeOffset.UtcNow.AddDays(3), ct);
        var semanaSiguiente = await EjecutarAsync(api, flota.Empresa, DateTimeOffset.UtcNow.AddDays(7).AddMinutes(1), ct);

        primera.Should().Equal("RLQ001");
        mismaSemana.Should().BeEmpty();
        semanaSiguiente.Should().Equal("RLQ001");
        var ejecuciones = await SqlFlota.FilasAsync(api, """
            SELECT i.placa FROM impuestos.liquidacion_item_intentos t JOIN impuestos.liquidacion_items i ON i.id = t.item_id
             WHERE t.tenant_id = @t AND t.disparo = 'LIQUIDAR_AHORA'
            """, ct, ("t", flota.Empresa));
        ejecuciones.Select(e => (string)e["placa"]!).Should().Equal("RLQ001", "RLQ001");
    }

    [Fact]
    public async Task G7_desactivada_por_defecto_no_reliquida()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "RLD001");
        await EntornoLibro.ObligacionAsync(flota, 0, 2026, ct, o => o.VencimientoRecibo = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-3));

        (await EjecutarAsync(api, flota.Empresa, DateTimeOffset.UtcNow, ct)).Should().BeEmpty();
    }

    private static async Task<IReadOnlyList<string>> EjecutarAsync(Api.ApiDePrueba api, Guid empresa, DateTimeOffset ahora, CancellationToken ct)
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ReliquidacionProgramada>().EjecutarAsync(empresa, ahora, ct);
    }
}
