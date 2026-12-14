using Flit.Impuestos.Api.Modulos.Libro;
using Flit.Impuestos.Api.Modulos.Proyeccion;
using Flit.Impuestos.Domain.Flota;
using Flit.Impuestos.Domain.Libro;
using FluentAssertions;
using Xunit;

namespace Flit.Impuestos.Tests.Proyeccion;

/// <summary>
/// HU #14959 — pruebas numéricas de la proyección (plan de revisión 2026-12-11 C6–C8, C16, C23; G-3, G-5, G-8): tramos inclusivos y sin
/// huecos, +0,2 % en Bogotá y Cundinamarca, tope 1 % eléctrico, depreciación por edad, beneficio eco solo en 11/25/05 y hasta 5 años,
/// acantilado eco, exclusiones, redondeo a miles y vehículos nuevos. Sin base de datos.
/// </summary>
/// <example>
/// <code>
/// MotorProyeccion.Milaje(Catalogo, 100_000_000m, "11", "COMBUSTION"); // 27
/// </code>
/// </example>
public sealed class ProyeccionNumericaTests
{
    private static readonly CatalogoProyeccion Catalogo = new(
        [new TarifaProyeccion(0m, 57_349_000m, 15m), new TarifaProyeccion(57_349_001m, 129_032_000m, 25m), new TarifaProyeccion(129_032_001m, null, 35m)],
        [new BeneficioProyeccion(AtributosVehiculo.Hibrido, 40m), new BeneficioProyeccion(AtributosVehiculo.Electrico, 60m)], 0.03m, 0.05m, 0.08m, 0.08m);

    private static readonly SimulacionProyeccion SinSimular = new();

    private static ResultadoProyeccion Proyectar(SimulacionProyeccion s, decimal cierre, params VehiculoProyeccion[] v) =>
        MotorProyeccion.Proyectar(Catalogo with { IpcOptimista = 0m, IpcBase = 0m, IpcConservador = 0m }, v, s, cierre, new Dictionary<string, decimal>());

    [Theory]
    [InlineData(100_000_000, "11", AtributosVehiculo.Combustion, 27)]
    [InlineData(100_000_000, "25", AtributosVehiculo.Combustion, 27)]
    [InlineData(100_000_000, "05", AtributosVehiculo.Combustion, 25)]
    [InlineData(100_000_000, "11", AtributosVehiculo.Electrico, 10)]
    [InlineData(40_000_000, "05", AtributosVehiculo.Electrico, 10)]
    [InlineData(57_349_000, "05", AtributosVehiculo.Combustion, 15)]
    [InlineData(57_349_000.5, "05", AtributosVehiculo.Combustion, 15)]
    [InlineData(500_000_000, "76", AtributosVehiculo.Hibrido, 35)]
    public void C6_tarifa_con_tramos_inclusivos_recargo_de_Bogota_y_Cundinamarca_y_tope_electrico(double avaluo, string depto, string energia, int milaje) =>
        MotorProyeccion.Milaje(Catalogo, (decimal)avaluo, depto, energia).Should().Be(milaje);

    [Fact]
    public void C6_validacion_de_tramos_detecta_huecos_y_solapes()
    {
        MotorProyeccion.TramosValidos([(0m, 57_349_000m), (57_349_001m, 129_032_000m), (129_032_001m, null)]).Should().BeTrue();
        MotorProyeccion.TramosValidos([(0m, 50_000_000m), (50_000_000m, null)]).Should().BeFalse("50 M está en los dos tramos");
        MotorProyeccion.TramosValidos([(0m, 50_000_000m), (60_000_000m, null)]).Should().BeFalse("hueco entre 50 M y 60 M");
        MotorProyeccion.TramosValidos([(1_000m, null)]).Should().BeFalse("el primero empieza en 0");
        MotorProyeccion.TramosValidos([(0m, null), (10m, 20m)]).Should().BeFalse("solo el último queda abierto");
    }

    [Fact]
    public void C7_hibrido_de_6_anios_en_Bogota_no_tiene_beneficio()
    {
        // 100 M × (1 − 4,5 %) = 95,5 M × 2,7 % = 2.578.500 → 2.579.000 (redondeo a miles por vehículo).
        var r = Proyectar(SinSimular, 0m, new VehiculoProyeccion("HIB006", 100_000_000m, AtributosVehiculo.Hibrido, "11", 6));

        r.Escenarios.Single(e => e.Escenario == "BASE").Total.Should().Be(2_579_000m);
        r.AhorroBeneficios.Should().Be(0m);
        r.VehiculosAcantiladoEco.Should().BeEmpty();
    }

    [Fact]
    public void C7_hibrido_de_2_anios_en_Bogota_tiene_beneficio_con_depreciacion_de_8_5()
    {
        // 100 M × (1 − 8,5 %) = 91,5 M × 2,7 % = 2.470.500 → pleno 2.471.000; con 40 % → 1.482.300 → 1.482.000.
        var r = Proyectar(SinSimular, 0m, new VehiculoProyeccion("HIB002", 100_000_000m, AtributosVehiculo.Hibrido, "11", 2));

        r.Escenarios.Single(e => e.Escenario == "BASE").Total.Should().Be(1_482_000m);
        r.AhorroBeneficios.Should().Be(989_000m);
    }

    [Fact]
    public void C7_beneficio_eco_solo_en_11_25_y_05()
    {
        var valle = Proyectar(SinSimular, 0m, new VehiculoProyeccion("HIB076", 100_000_000m, AtributosVehiculo.Hibrido, "76", 2));
        var antioquia = Proyectar(SinSimular, 0m, new VehiculoProyeccion("HIB005", 100_000_000m, AtributosVehiculo.Hibrido, "05", 2));

        valle.AhorroBeneficios.Should().Be(0m);
        valle.Escenarios.Single(e => e.Escenario == "BASE").Total.Should().Be(2_288_000m, "91,5 M × 2,5 % = 2.287.500");
        antioquia.AhorroBeneficios.Should().Be(915_000m, "2.288.000 − 1.373.000 (1.372.500 redondeado)");
    }

    [Fact]
    public void C7_acantilado_eco_son_los_eco_que_cumplen_5_anios_en_departamento_con_beneficio()
    {
        var r = Proyectar(SinSimular, 0m,
            new VehiculoProyeccion("ACA005", 80_000_000m, AtributosVehiculo.Electrico, "25", 5),
            new VehiculoProyeccion("ACA004", 80_000_000m, AtributosVehiculo.Electrico, "25", 4),
            new VehiculoProyeccion("VAL005", 80_000_000m, AtributosVehiculo.Hibrido, "76", 5),
            new VehiculoProyeccion("COM005", 80_000_000m, AtributosVehiculo.Combustion, "11", 5));

        r.VehiculosAcantiladoEco.Should().Equal(new AcantiladoEcoDto("ACA005", AtributosVehiculo.Electrico, 5));
    }

    [Fact]
    public void C8_G3_escenarios_con_nombre_de_IPC_y_simulado_con_variacion_frente_al_cierre()
    {
        var v = new VehiculoProyeccion("BAS001", 50_000_000m, AtributosVehiculo.Combustion, "05", 10);

        var r = MotorProyeccion.Proyectar(Catalogo, [v], new SimulacionProyeccion(Ipc: 4.5m), 700_000m, new Dictionary<string, decimal> { ["COMBUSTION"] = 700_000m });

        r.Escenarios.Select(e => (e.Escenario, e.Nombre)).Should().Equal(("OPTIMISTA", "IPC 3 %"), ("BASE", "IPC 5 %"), ("CONSERVADOR", "IPC 8 %"), ("SIMULADO", "IPC 4,5 %"));
        // 50 M × 0,955 × 1,045 = 49.898.750 × 1,5 % = 748.481,25 → 748.000; frente a 700.000 → +6,9 %.
        var simulado = r.Escenarios.Single(e => e.Escenario == "SIMULADO");
        simulado.Total.Should().Be(748_000m);
        simulado.VariacionVsCierre.Should().Be(6.9m);
        r.PorEnergia.Should().Equal(new EnergiaProyeccionDto("COMBUSTION", 700_000m, 748_000m));
    }

    [Fact]
    public void Vehiculos_nuevos_con_el_promedio_del_diseno()
    {
        // 10 nuevos, 30 % eléctricos: 3 × 1.450.000 × (1 − 9 %) = 3.958.500 y 7 × 3.150.000 = 22.050.000.
        var r = Proyectar(new SimulacionProyeccion(VehiculosNuevos: 10, PorcentajeElectricos: 30m), 0m);

        r.Escenarios.Single(e => e.Escenario == "BASE").Total.Should().Be(26_008_500m);
        r.Escenarios.Single(e => e.Escenario == "BASE").Placas.Should().Be(10);
        r.Escenarios.Single(e => e.Escenario == "BASE").VariacionVsCierre.Should().BeNull("sin cierre no hay variación");
    }

    [Fact]
    public void C16_G5_excluye_sin_obligacion_oficial_y_publico_y_cuenta_el_servicio_null()
    {
        PlacaGerencial P(int i, string? servicio) => new()
        {
            Id = Guid.Parse($"0193b0a0-0000-7000-8000-{i:D12}"), Placa = $"SEL{i:D3}", Servicio = servicio, Energia = AtributosVehiculo.Combustion,
            Departamento = "05", Avaluo = 40_000_000m, ModeloAnio = 2020, FechaMatricula = new DateOnly(2021, 5, 1),
        };
        var placas = new[] { P(1, "PARTICULAR"), P(2, "OFICIAL"), P(3, "PUBLICO"), P(4, null), P(5, "PARTICULAR") };
        var exentas = new HashSet<Guid> { placas[4].Id };

        var (vehiculos, sinDato) = ProyeccionEndpoints.Seleccionar(placas, exentas, 2027);

        vehiculos.Select(v => v.Placa).Should().Equal("SEL001", "SEL004");
        sinDato.Should().Be(1);
        vehiculos[0].Edad.Should().Be(5, "la edad sale de la fecha de matrícula (2021) en el año en curso (2026)");
    }
}
