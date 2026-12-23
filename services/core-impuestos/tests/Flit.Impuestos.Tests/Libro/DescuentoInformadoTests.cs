using Flit.Impuestos.Api.Modulos.Libro;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Domain.Libro;
using FluentAssertions;
using Xunit;

namespace Flit.Impuestos.Tests.Libro;

/// <summary>
/// HU #14959 (E5) — descuento informado por el portal y sobrecosto por mora (D3=c, D6=b): el descuento es el <c>discounts</c> de la
/// última observación con deuda; Bogotá (null) no suma y cuenta como «vigencia sin dato»; mora = sanción + intereses; ninguna
/// respuesta trae porcentaje, tramo, ahorro perdido ni tasa de captura.
/// </summary>
/// <example>
/// <code>
/// var r = CalculadoraLibro.Descuentos(obligaciones); // r.DescuentoInformado, r.VigenciasSinDato, r.SobrecostoMora
/// </code>
/// </example>
public sealed class DescuentoInformadoTests
{
    private static ObligacionFiscal O(int vigencia, decimal? descuento, decimal? sancion = 0m, decimal? intereses = 0m, string estado = EstadosObligacion.Abierta) =>
        new() { Vigencia = vigencia, Estado = estado, DescuentoUltimo = descuento, SancionUltima = sancion, InteresesUltimos = intereses, TotalUltimo = 1_000_000m };

    public static TheoryData<string, decimal?, decimal?, decimal?, decimal?, decimal?> Casos => new()
    {
        { "con descuento", 88_400m, 0m, 0m, 88_400m, 0m },
        { "descuento cero", 0m, 0m, 0m, 0m, 0m },
        { "Bogotá sin dato", null, 0m, 0m, null, 0m },
        { "mora", 0m, 50_000m, 30_000m, 0m, 80_000m },
        { "mora sin dato", 10m, null, 30_000m, 10m, null },
    };

    [Theory]
    [MemberData(nameof(Casos))]
    public void E5_metricas_por_obligacion(string caso, decimal? descuento, decimal? sancion, decimal? intereses, decimal? esperadoDescuento, decimal? esperadaMora)
    {
        var o = O(2026, descuento, sancion, intereses);

        CalculadoraLibro.DescuentoInformado(o).Should().Be(esperadoDescuento, caso);
        CalculadoraLibro.SobrecostoMora(o).Should().Be(esperadaMora, caso);
    }

    [Fact]
    public void E5_bogota_no_suma_y_cuenta_como_sin_dato()
    {
        var r = CalculadoraLibro.Descuentos([O(2026, 88_400m), O(2026, null), O(2025, 10_000m, 50_000m, 30_000m)]);

        r.DescuentoInformado.Should().Be(98_400m);
        r.VigenciasSinDato.Should().Be(1);
        r.SobrecostoMora.Should().Be(80_000m);
    }

    [Fact]
    public void E5_vigencia_pagada_conserva_el_descuento_informado_antes_del_pago()
    {
        var pagada = O(2025, 12_000m, estado: EstadosObligacion.Pagada);

        CalculadoraLibro.DescuentoInformado(pagada).Should().Be(12_000m);
        CalculadoraLibro.Descuentos([pagada]).DescuentoInformado.Should().Be(12_000m);
    }

    [Fact]
    public void E5_sin_porcentaje_tramo_ni_ahorro_perdido_en_el_contrato()
    {
        var yaml = File.ReadAllText(Path.Combine(Raiz(), "contracts", "openapi", "impuestos.v1.yaml"));
        var gerencial = yaml[yaml.IndexOf("    MezclaFuentes:", StringComparison.Ordinal)..];

        foreach (var prohibido in new[] { "porcentajeDescuento", "tramo:", "tramoDescuento", "ahorroPerdido", "tasaCaptura" })
            gerencial.Should().NotContain(prohibido);
    }

    private static string Raiz()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "contracts")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("contracts/");
    }
}
