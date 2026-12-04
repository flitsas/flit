using Flit.Impuestos.Api.Modulos.Ejecucion;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Flit.Impuestos.Tests.Ejecucion;

/// <summary>
/// El freno hacia el scraper deja salir juntas tantas placas como <c>Rafaga</c> y la siguiente espera la reposición de
/// <c>TasaPorSegundo</c>. Sin reposición automática: la novena ficha entra solo con <see cref="FrenoGlobal.Reponer"/>.
/// </summary>
public sealed class FrenoGlobalTests
{
    [Fact]
    public async Task La_rafaga_deja_pasar_ocho_POST_juntos_y_el_noveno_espera_la_tasa()
    {
        var ct = TestContext.Current.CancellationToken;
        using var freno = new FrenoGlobal(
            Options.Create(new OpcionesEjecucion { Rafaga = 8, TasaPorSegundo = 8 }),
            TimeProvider.System,
            autoReponer: false);

        var ocho = Enumerable.Range(0, 8).Select(_ => freno.EsperarTurnoAsync(ct)).ToArray();
        await Task.WhenAll(ocho).WaitAsync(TimeSpan.FromSeconds(2), ct);

        var noveno = freno.EsperarTurnoAsync(ct);
        await Task.Delay(freno.PeriodoReposicion + TimeSpan.FromMilliseconds(50), ct);
        noveno.IsCompleted.Should().BeFalse("la ráfaga es 8; el noveno POST espera una ficha");

        freno.Reponer().Should().BeTrue();
        await noveno.WaitAsync(TimeSpan.FromSeconds(2), ct);
        (freno.PeriodoReposicion, freno.FichasPorPeriodo).Should().Be((TimeSpan.FromMilliseconds(125), 1));
    }
}
