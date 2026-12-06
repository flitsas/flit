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

        var elegidas = SeleccionCupoDepartamento.Elegir(placas, p => p.Departamento, new Dictionary<string, int>());

        elegidas.Should().ContainSingle().Which.Orden.Should().Be(0);
    }

    [Fact]
    public void Ocho_departamentos_distintos_llenan_el_cupo()
    {
        var placas = Enumerable.Range(0, 8).Select(i => new Placa(i.ToString("00"), i)).ToList();

        var elegidas = SeleccionCupoDepartamento.Elegir(placas, p => p.Departamento, new Dictionary<string, int>());

        elegidas.Should().HaveCount(8);
    }

    [Fact]
    public void Un_departamento_en_vuelo_se_omite_y_el_cupo_lo_ocupan_otros()
    {
        var placas = new[] { new Placa("05", 0), new Placa("08", 1), new Placa("11", 2), new Placa("05", 3) };

        var elegidas = SeleccionCupoDepartamento.Elegir(placas, p => p.Departamento, new Dictionary<string, int> { ["05"] = 1 });

        elegidas.Select(p => p.Departamento).Should().Equal("08", "11");
    }

    [Fact]
    public void Si_solo_espera_el_departamento_que_ya_esta_en_vuelo_la_rafaga_queda_vacia()
    {
        var placas = new[] { new Placa("05", 0), new Placa("05", 1) };

        var elegidas = SeleccionCupoDepartamento.Elegir(placas, p => p.Departamento, new Dictionary<string, int> { ["05"] = 1 });

        elegidas.Should().BeEmpty();
    }

    [Fact]
    public void Con_un_solo_departamento_libre_la_rafaga_lleva_una()
    {
        var placas = Enumerable.Range(0, 5).Select(i => new Placa("25", i)).ToList();

        var elegidas = SeleccionCupoDepartamento.Elegir(placas, p => p.Departamento, new Dictionary<string, int>());

        elegidas.Should().ContainSingle();
    }

    private sealed record Placa(string Departamento, int Orden);
}
