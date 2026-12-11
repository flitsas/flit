using Flit.Impuestos.Api.Modulos.Liquidaciones;
using FluentAssertions;
using Xunit;

namespace Flit.Impuestos.Tests.Flota;

/// <summary>
/// HU #14959 (ajustes Kyverum D, revisión de seguridad I-3, Ley 1581) — saneamiento del <c>message</c> del portal antes de
/// publicarlo como <c>motivoNoLiquidable</c>: sin caracteres de control, espacios colapsados, máximo 300 caracteres, y el literal
/// genérico si el texto trae una secuencia de 6 o más dígitos (posible documento) o un correo.
/// </summary>
/// <example>
/// <code>
/// MotivoNoLiquidable.Sanear("La vigencia 2024 se encuentra en proceso fiscal"); // igual
/// MotivoNoLiquidable.Sanear("Propietario 1020304050 en cobro coactivo");      // MotivoNoLiquidable.LiteralGenerico
/// </code>
/// </example>
public sealed class MotivoNoLiquidableTests
{
    private const string Generico =
        "El portal no permite liquidar esta vigencia en línea (posible cobro coactivo, bloqueo o acuerdo de pago).";

    [Fact]
    public void Texto_normal_sale_sin_caracteres_de_control_y_con_los_espacios_colapsados()
    {
        MotivoNoLiquidable.Sanear("  La vigencia 2024\tse encuentra\u0007 en \r\n proceso   fiscal (12345) ")
            .Should().Be("La vigencia 2024 se encuentra en proceso fiscal (12345)", "5 dígitos o un año no son un documento");
    }

    [Theory]
    [InlineData("Cobro coactivo al propietario 1020304050")]
    [InlineData("Expediente 123456 en acuerdo de pago")]
    public void Con_seis_o_mas_digitos_devuelve_el_literal_generico(string mensaje)
    {
        MotivoNoLiquidable.Sanear(mensaje).Should().Be(Generico);
    }

    [Theory]
    [InlineData("Comuníquese con cobros@hacienda.gov.co para el acuerdo")]
    [InlineData("Escriba a Persona.Uno+x@correo.example")]
    public void Con_un_correo_devuelve_el_literal_generico(string mensaje)
    {
        MotivoNoLiquidable.Sanear(mensaje).Should().Be(Generico);
    }

    [Fact]
    public void Recorta_a_300_caracteres()
    {
        var largo = string.Concat(Enumerable.Repeat("vigencia en proceso fiscal ", 20));

        var saneado = MotivoNoLiquidable.Sanear(largo);

        saneado.Should().NotBeNull();
        saneado!.Length.Should().Be(300);
        largo.Should().StartWith(saneado);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\u0007 ")]
    public void Sin_texto_util_devuelve_null(string? mensaje)
    {
        MotivoNoLiquidable.Sanear(mensaje).Should().BeNull();
    }

    [Fact]
    public void El_literal_generico_es_el_del_contrato()
    {
        MotivoNoLiquidable.LiteralGenerico.Should().Be(Generico);
    }
}
