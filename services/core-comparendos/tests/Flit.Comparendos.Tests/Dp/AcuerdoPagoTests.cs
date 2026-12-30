using Flit.Comparendos.Domain.Dp.Cartas;
using FluentAssertions;
using Xunit;

namespace Flit.Comparendos.Tests.Dp;

public sealed class AcuerdoPagoTests
{
    [Theory(DisplayName = "Consta por el código de cartera o, si la fuente no lo manda, por sus palabras")]
    [InlineData("2", null, null)]
    [InlineData("14", null, null)]
    [InlineData(" 019 ", null, null)]
    [InlineData(null, "Acuerdo de pago", "Vigente")]
    [InlineData("", " ACUERDO  DE PAGO ", null)]
    [InlineData(null, null, "Con acuerdo de pago")]
    [InlineData("1", "Pendiente de pago", "Acuerdo de pago")]
    [InlineData(null, "acuérdo de págo", null)]
    [InlineData(null, "Acuerdo de pago incumplido", null)]
    [InlineData(null, "No pagado, con acuerdo de pago", null)]
    public void Consta(string? codigo, string? cartera, string? fuente) => AcuerdoPago.Consta(codigo, cartera, fuente).Should().BeTrue();

    [Theory(DisplayName = "Lo demás no es un acuerdo")]
    [InlineData(null, null, null)]
    [InlineData("12", "Cobro coactivo", "Vigente")]
    [InlineData("1", "Pendiente de pago", "Pendiente")]
    [InlineData("20", null, null)]
    [InlineData("0", " ", "")]
    [InlineData(null, "Sin acuerdo de pago", null)]
    [InlineData(null, null, "SIN NINGÚN ACUERDO DE PAGO")]
    [InlineData(null, "no tiene  acuerdo de pago", null)]
    public void NoConsta(string? codigo, string? cartera, string? fuente) => AcuerdoPago.Consta(codigo, cartera, fuente).Should().BeFalse();
}
