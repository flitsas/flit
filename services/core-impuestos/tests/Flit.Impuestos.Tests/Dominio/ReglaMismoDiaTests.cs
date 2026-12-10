using Flit.Impuestos.Domain.Liquidaciones;
using FluentAssertions;
using Xunit;

namespace Flit.Impuestos.Tests.Dominio;

public sealed class ReglaMismoDiaTests
{
    [Fact]
    public void La_carga_automatica_no_liquida_si_hoy_ya_hubo_exito()
    {
        ReglaMismoDia.DebeLiquidar(manual: false, huboExitoHoy: true).Should().BeFalse();
    }

    [Fact]
    public void La_carga_automatica_liquida_si_la_del_dia_fallo()
    {
        ReglaMismoDia.DebeLiquidar(manual: false, huboExitoHoy: false).Should().BeTrue();
    }

    [Fact]
    public void La_carga_manual_liquida_aunque_hoy_ya_hubo_exito()
    {
        ReglaMismoDia.DebeLiquidar(manual: true, huboExitoHoy: true).Should().BeTrue();
    }
}
