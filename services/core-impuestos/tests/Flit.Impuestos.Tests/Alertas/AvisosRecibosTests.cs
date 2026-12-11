using Flit.Impuestos.Api.Modulos.Alertas;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Tests.Flota;
using Flit.Impuestos.Tests.Libro;
using Flit.Impuestos.Tests.Liquidaciones;
using Flit.Impuestos.Tests.Resultados;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Impuestos.Tests.Alertas;

/// <summary>
/// HU #14959 (G5) — avisos de recibos por vencer: uno al día en la campana con «N placas con recibo por vencer · $X M» y un resumen
/// semanal por la outbox de notificaciones a los correos de aviso de la compañía; las placas sin <c>dueDate</c> no generan aviso.
/// </summary>
/// <example>
/// <code>
/// await scope.ServiceProvider.GetRequiredService&lt;AvisosRecibosPorVencer&gt;().EmitirAsync(empresa, ahora, ct);
/// </code>
/// </example>
public sealed class AvisosRecibosTests
{
    [Fact]
    public async Task G5_aviso_en_la_campana_y_resumen_semanal_por_correo()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var placas = Enumerable.Range(1, 12).Select(i => $"AVR{i:D3}").ToArray();
        var flota = await EntornoFlota.CrearAsync(api, ct, placas);
        var correo = $"admin-{Guid.NewGuid():N}@empresa.test";
        await SqlFlota.EjecutarAsync(api, "UPDATE impuestos.configuracion_empresa SET correos_aviso = ARRAY[@c]::varchar(254)[] WHERE tenant_id = @t", ct, ("c", correo), ("t", flota.Empresa));
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-5));
        for (var i = 0; i < 12; i++)
            await EntornoLibro.ObligacionAsync(flota, i, 2026, ct, o => { o.VencimientoRecibo = hoy.AddDays(6); o.TotalUltimo = 14_200_000m / 12; });

        await EmitirAsync(api, flota.Empresa, ct);
        await EmitirAsync(api, flota.Empresa, ct);

        var avisos = (await EntornoMasiva.NotificacionesAsync(api, flota.Empresa, ct)).Where(n => n.Tipo == AvisosRecibosPorVencer.TipoNotificacion).ToList();
        avisos.Should().ContainSingle("uno por día");
        avisos[0].Texto.Should().Be("12 placas con recibo por vencer · $14,2 M");
        avisos[0].LiquidacionId.Should().BeNull();
        var correos = (await EntornoMasiva.CorreosAsync(api, ct)).Where(m => m.Payload.Contains(correo, StringComparison.Ordinal)).ToList();
        correos.Should().ContainSingle("resumen semanal: una vez por semana");
        var datos = EntornoMasiva.Datos(correos[0]);
        datos.GetProperty("plantilla").GetString().Should().Be(AvisosRecibosPorVencer.Plantilla);
        datos.GetProperty("html").GetString().Should().NotContain("AVR001", "sin placas en el correo");
    }

    [Fact]
    public async Task G5_sin_fecha_limite_no_genera_aviso()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "SFL001");
        await EntornoLibro.ObligacionAsync(flota, 0, 2026, ct, o => o.VencimientoRecibo = null);

        await EmitirAsync(api, flota.Empresa, ct);

        (await EntornoMasiva.NotificacionesAsync(api, flota.Empresa, ct)).Should().NotContain(n => n.Tipo == AvisosRecibosPorVencer.TipoNotificacion);
    }

    private static async Task EmitirAsync(Api.ApiDePrueba api, Guid empresa, CancellationToken ct)
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AvisosRecibosPorVencer>().EmitirAsync(empresa, DateTimeOffset.UtcNow, ct);
    }
}
