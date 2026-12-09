using Flit.Diagnostico.Api.Modulos.Consultas;
using FluentAssertions;
using Xunit;

namespace Flit.Diagnostico.Tests.Consultas;

/// <summary>La ráfaga del impuesto no manda dos placas del mismo departamento mientras el cupo se llena con otros.</summary>
public sealed class SeleccionCupoDepartamentoTests
{
    [Fact]
    public void Ocho_del_mismo_departamento_y_ninguna_en_vuelo_dejan_salir_una()
    {
        var placas = Enumerable.Range(0, 8).Select(i => new Placa("05", i)).ToList();

        var elegidas = SeleccionCupoDepartamento.Elegir(placas, p => p.Departamento, new Dictionary<string, int>(), topePara: UnaPorDepartamento);

        elegidas.Should().ContainSingle().Which.Orden.Should().Be(0);
    }

    [Fact]
    public void Ocho_departamentos_distintos_llenan_el_cupo()
    {
        var placas = Enumerable.Range(0, 8).Select(i => new Placa(i.ToString("00"), i)).ToList();

        var elegidas = SeleccionCupoDepartamento.Elegir(placas, p => p.Departamento, new Dictionary<string, int>(), topePara: UnaPorDepartamento);

        elegidas.Should().HaveCount(8);
    }

    [Fact]
    public void Un_departamento_en_vuelo_se_omite_y_el_cupo_lo_ocupan_otros()
    {
        var placas = new[] { new Placa("05", 0), new Placa("08", 1), new Placa("11", 2), new Placa("05", 3) };

        var elegidas = SeleccionCupoDepartamento.Elegir(placas, p => p.Departamento, new Dictionary<string, int> { ["05"] = 1 }, topePara: UnaPorDepartamento);

        elegidas.Select(p => p.Departamento).Should().Equal("08", "11");
    }

    [Fact]
    public void Si_solo_espera_el_departamento_que_ya_esta_en_vuelo_la_rafaga_queda_vacia()
    {
        var placas = new[] { new Placa("05", 0), new Placa("05", 1) };

        var elegidas = SeleccionCupoDepartamento.Elegir(placas, p => p.Departamento, new Dictionary<string, int> { ["05"] = 1 }, topePara: UnaPorDepartamento);

        elegidas.Should().BeEmpty();
    }

    [Fact]
    public void Con_un_solo_departamento_libre_la_rafaga_lleva_una()
    {
        var placas = Enumerable.Range(0, 5).Select(i => new Placa("25", i)).ToList();

        var elegidas = SeleccionCupoDepartamento.Elegir(placas, p => p.Departamento, new Dictionary<string, int>(), topePara: UnaPorDepartamento);

        elegidas.Should().ContainSingle();
    }

    [Fact]
    public void Cada_departamento_usa_su_propio_tope()
    {
        var placas = Mezclados.Select((d, i) => new Placa(d, i)).ToList();

        var elegidas = SeleccionCupoDepartamento.Elegir(placas, p => p.Departamento, new Dictionary<string, int>(), 8, d => d switch { "11" => 3, "05" => 2, _ => 1 });

        elegidas.GroupBy(p => p.Departamento).ToDictionary(g => g.Key, g => g.Count())
            .Should().BeEquivalentTo(new Dictionary<string, int> { ["11"] = 3, ["05"] = 2, ["25"] = 1 });
    }

    [Fact]
    public void El_tope_del_departamento_cuenta_las_que_ya_estan_en_vuelo()
    {
        var placas = Enumerable.Range(0, 4).Select(i => new Placa("11", i)).ToList();

        var elegidas = SeleccionCupoDepartamento.Elegir(placas, p => p.Departamento, new Dictionary<string, int> { ["11"] = 2 }, 8, _ => 3);

        elegidas.Should().ContainSingle().Which.Orden.Should().Be(0);
    }

    [Fact]
    public void La_excepcion_del_departamento_gana_al_tope_general()
    {
        var opciones = new OpcionesCupoImpuesto { Cupo = 8, MaxPorDepartamento = 2, PorDepartamento = { ["11"] = 4, ["05"] = 3 } };

        (opciones.TopePara("11"), opciones.TopePara("05")).Should().Be((4, 3));
    }

    [Fact]
    public void Sin_excepcion_el_departamento_usa_el_tope_general()
    {
        var opciones = new OpcionesCupoImpuesto { Cupo = 8, MaxPorDepartamento = 2, PorDepartamento = { ["11"] = 4 } };

        opciones.TopePara("25").Should().Be(2);
    }

    [Fact]
    public void El_tope_general_por_defecto_es_dos()
    {
        SeleccionCupoDepartamento.MaximoPorDepartamentoPorDefecto.Should().Be(2);
        new OpcionesCupoImpuesto().TopePara("25").Should().Be(2);
    }

    [Theory]
    [InlineData(2, 0, 1)]
    [InlineData(2, -3, 1)]
    [InlineData(2, 20, 8)]
    [InlineData(0, null, 1)]
    [InlineData(50, null, 8)]
    public void Un_tope_fuera_de_rango_se_acota_entre_uno_y_el_cupo(int general, int? excepcion, int esperado)
    {
        var opciones = new OpcionesCupoImpuesto { Cupo = 8, MaxPorDepartamento = general };
        if (excepcion is { } e)
            opciones.PorDepartamento["11"] = e;

        opciones.TopePara("11").Should().Be(esperado);
    }

    private static readonly string[] Mezclados = ["11", "11", "11", "11", "05", "05", "05", "25", "25"];

    private static int UnaPorDepartamento(string departamento) => 1;

    private sealed record Placa(string Departamento, int Orden);
}
