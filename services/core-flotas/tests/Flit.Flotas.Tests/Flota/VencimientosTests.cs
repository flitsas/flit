using Flit.Flotas.Api.Modulos.Flota;
using FluentAssertions;
using Xunit;

namespace Flit.Flotas.Tests.Flota;

/// <summary>Estado de los vencimientos, portado de <c>shared/vencimientos.ts</c> de Kyverum (ADR-0102).</summary>
public sealed class VencimientosTests
{
    private static readonly DateOnly Hoy = new(2026, 12, 16);

    [Theory]
    [InlineData("2026-12-15", "vencido", -1)]
    [InlineData("2026-12-16", "por_vencer", 0)]
    [InlineData("2027-01-15", "por_vencer", 30)]
    [InlineData("2027-01-16", "vigente", 31)]
    public void Clasifica_por_dias_que_faltan(string vence, string clave, int dias)
    {
        var estado = Vencimientos.Estado(DateOnly.Parse(vence), Hoy);

        estado.Codigo.Should().Be(clave);
        estado.Dias.Should().Be(dias);
    }

    [Fact]
    public void Sin_fecha_es_sin_dato() =>
        Vencimientos.Estado(null, Hoy).Should().Be(new EstadoVencimiento(ClaveVencimiento.SinDato, null));

    [Fact]
    public void Un_documento_vencido_saca_a_la_placa_de_por_vencer()
    {
        var vencido = new DateOnly(2026, 12, 1);
        var proximo = new DateOnly(2026, 12, 30);

        Vencimientos.AlgunoVencido(vencido, proximo, Hoy).Should().BeTrue();
        Vencimientos.AlgunoPorVencer(vencido, proximo, Hoy).Should().BeFalse();
        Vencimientos.AlgunoPorVencer(null, proximo, Hoy).Should().BeTrue();
    }

    [Theory]
    [InlineData("1999-12-31", false)]
    [InlineData("2000-01-01", true)]
    [InlineData("2100-12-31", true)]
    [InlineData("2101-01-01", false)]
    public void Acepta_solo_fechas_entre_2000_y_2100(string fecha, bool valida) =>
        Vencimientos.FechaValida(DateOnly.Parse(fecha)).Should().Be(valida);
}
