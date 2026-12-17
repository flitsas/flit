using Flit.Flotas.Api.Modulos.Flota;
using FluentAssertions;
using Xunit;

namespace Flit.Flotas.Tests.Flota;

/// <summary>Lectura de placas, portada de <c>shared/placas.ts</c> de Kyverum (ADR-0102).</summary>
public sealed class PlacasTests
{
    [Theory]
    [InlineData("ABC123")]
    [InlineData("ABC12D")]
    [InlineData("A12345")]
    [InlineData("AB1234")]
    [InlineData("ABC12")]
    public void Reconoce_las_formas_de_placa(string placa) => Placas.EsPlaca(placa).Should().BeTrue();

    [Theory]
    [InlineData("ABCD12")]
    [InlineData("12345")]
    [InlineData("A1")]
    [InlineData("ENE24")]
    [InlineData("RTM24")]
    [InlineData("")]
    public void Rechaza_lo_que_no_es_placa_incluidas_abreviaturas(string texto) => Placas.EsPlaca(texto).Should().BeFalse();

    [Fact]
    public void Une_placas_separadas_por_guion_o_espacio_y_no_repite()
    {
        var leidas = Placas.Leer("abc-123, DEF 456\nghi 789 ABC123");

        leidas.Placas.Should().Equal("ABC123", "DEF456", "GHI789");
        leidas.Repetidas.Should().Be(1);
        leidas.Descartes.Should().BeEmpty();
    }

    [Fact]
    public void Dice_que_descarta()
    {
        var leidas = Placas.Leer("ABC123 hola ENE24 ABC123");

        leidas.Placas.Should().Equal("ABC123");
        leidas.Descartes.Should().Equal("HOLA", "ENE24");
        leidas.Repetidas.Should().Be(1);
    }

    [Fact]
    public void Normaliza_sin_espacios_ni_guiones() => Placas.Normalizar(" abc-123 ").Should().Be("ABC123");
}
