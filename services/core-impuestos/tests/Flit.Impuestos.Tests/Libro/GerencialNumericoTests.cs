using Flit.Impuestos.Api.Modulos.Liquidaciones;
using Flit.Impuestos.Api.Modulos.Estadisticas;
using Flit.Impuestos.Api.Modulos.Libro;
using Flit.Impuestos.Domain.Flota;
using Flit.Impuestos.Domain.Libro;
using FluentAssertions;
using Xunit;

namespace Flit.Impuestos.Tests.Libro;

/// <summary>
/// HU #14959 — pruebas numéricas del reporte gerencial (plan de revisión 2026-12-11 §2, C1–C5, C11–C15, C17–C22, C24; decisiones G-1,
/// G-2, G-4 y G-6). Cada prueba fija el insumo y la cifra esperada del plan; sin base de datos.
/// </summary>
/// <example>
/// <code>
/// var k = GerencialEndpoints.Kpis(Alcance(A), Filtros(), filas, placas, Presupuestos(), Hoy, Deptos);
/// k.Cobertura.Porcentaje; // 20
/// </code>
/// </example>
public sealed class GerencialNumericoTests
{
    private const int Anio = 2026;
    private static readonly Guid A = Guid.Parse("0193b0a0-0000-7000-8000-00000000000a");
    private static readonly Guid B = Guid.Parse("0193b0a0-0000-7000-8000-00000000000b");
    private static readonly DateOnly Hoy = new(Anio, 6, 10);
    private static readonly DateTimeOffset T = new(Anio, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Dictionary<string, string> Deptos = new(StringComparer.Ordinal) { ["05"] = "Antioquia", ["11"] = "Bogotá D.C." };

    private static AlcanceLectura Alcance(params Guid[] empresas) =>
        new(empresas, empresas.Length > 1, empresas.ToDictionary(e => e, e => new ReferenciaDto(e, e == A ? "A" : "B")));

    private static FiltrosGerenciales Filtros(string? departamento = null) => new(Anio, departamento, null, null, null);

    private static PlacaGerencial Placa(int i, Guid? empresa = null, bool liquidada = true, string? depto = "05", string? energia = AtributosVehiculo.Combustion, int? modelo = 2020) => new()
    {
        Id = Id(i), TenantId = empresa ?? A, Placa = $"PLC{i:D3}", Departamento = depto, Servicio = "PARTICULAR", Energia = energia, ModeloAnio = modelo,
        Avaluo = 50_000_000m, ObservadoEn = liquidada ? T.AddDays(i) : null,
    };

    private static FilaGerencial Fila(int i, string estado, Guid? empresa = null, decimal? pleno = 1_000_000m, decimal? total = 900_000m) => new()
    {
        Id = Guid.NewGuid(), TenantId = empresa ?? A, Placa = $"PLC{i:D3}", PlacaId = Id(i), Vigencia = Anio, Departamento = "05", Estado = estado,
        ImpuestoPleno = pleno, TotalInicial = total, TotalUltimo = total, Descuento = 0m, Sancion = 0m, Intereses = 0m,
        ValorPagado = estado == EstadosObligacion.Pagada ? total : null, Fuente = estado == EstadosObligacion.Pagada ? FuentesPago.Portal : null,
        FechaPago = estado == EstadosObligacion.Pagada ? new DateOnly(Anio, 4, 15) : null, PrimeraObservacion = T, UltimaObservacionDeuda = T,
        Ventana = 15, Servicio = "PARTICULAR", Energia = AtributosVehiculo.Combustion, ModeloAnio = 2020, Avaluo = 50_000_000m,
    };

    private static Guid Id(int i) => Guid.Parse($"0193b0a0-0000-7000-8000-{i:D12}");

    private static PresupuestosGerenciales SinPresupuesto(params Guid[] empresas) =>
        new(new Dictionary<Guid, decimal>(), empresas.ToDictionary(e => e, _ => 0));

    private static KpisGerencialesDto Kpis(IReadOnlyList<FilaGerencial> filas, IReadOnlyList<PlacaGerencial> placas, PresupuestosGerenciales? p = null, FiltrosGerenciales? f = null, params Guid[] empresas) =>
        GerencialEndpoints.Kpis(Alcance(empresas.Length == 0 ? [A] : empresas), f ?? Filtros(), filas, placas, p ?? SinPresupuesto(A), Hoy, Deptos);

    [Fact]
    public void C4_cobertura_2_pagadas_1_pendiente_7_sin_liquidar_da_20_por_ciento()
    {
        var placas = Enumerable.Range(1, 10).Select(i => Placa(i, liquidada: i <= 3)).ToList();
        var filas = new[] { Fila(1, EstadosObligacion.Pagada), Fila(2, EstadosObligacion.Pagada), Fila(3, EstadosObligacion.Abierta) };

        var k = Kpis(filas, placas);

        k.Cobertura.Should().Be(new CoberturaDto(2, 10, 20m));
        k.Kpis.Single(x => x.Codigo == "COBERTURA_FLOTA").Valor.Should().Be(20m);
        k.TotalPlacas.Should().Be(10);
        k.ConteoPorEstado.Should().BeEquivalentTo([new ConteoEstadoDto("PAGADA", 2), new ConteoEstadoDto("PENDIENTE", 1), new ConteoEstadoDto("SIN_LIQUIDAR", 7)]);
    }

    [Fact]
    public void C4_placa_liquidada_sin_deuda_y_exenta_verificada_cuentan_como_cubiertas_y_la_fallida_no()
    {
        // 1: sin deuda en la última ejecución exitosa (sin obligación del año); 2: SIN_OBLIGACION; 3: solo ejecuciones fallidas.
        var placas = new[] { Placa(1), Placa(2), Placa(3, liquidada: false) };
        var filas = new[] { Fila(2, EstadosObligacion.SinObligacion, pleno: null, total: null) };

        var k = Kpis(filas, placas);

        k.Cobertura.Should().Be(new CoberturaDto(2, 3, 66.7m));
        k.ConteoPorEstado.Should().BeEquivalentTo([new ConteoEstadoDto("SIN_OBLIGACION", 2), new ConteoEstadoDto("SIN_LIQUIDAR", 1)]);
    }

    [Fact]
    public void C5_ejecucion_con_filtro_prorratea_el_presupuesto_por_placas_del_filtro()
    {
        // Compañía con 1.000 M y 10 placas activas; el filtro deja 4 placas → presupuesto 400 M; comprometido 300 M → 75 %.
        var placas = Enumerable.Range(1, 4).Select(i => Placa(i)).ToList();
        var filas = new[]
        {
            Fila(1, EstadosObligacion.Pagada, total: 100_000_000m), Fila(2, EstadosObligacion.Pagada, total: 100_000_000m),
            Fila(3, EstadosObligacion.Abierta, total: 100_000_000m),
        };
        var p = new PresupuestosGerenciales(new Dictionary<Guid, decimal> { [A] = 1_000_000_000m }, new Dictionary<Guid, int> { [A] = 10 });

        var k = Kpis(filas, placas, p, Filtros("05"));

        k.PresupuestoProrrateado.Should().BeTrue();
        k.Ejecucion.Should().Be(new EjecucionDto(400_000_000m, 300_000_000m, 75m, 100_000_000m));
        k.Kpis.Single(x => x.Codigo == "EJECUCION_PRESUPUESTAL").Valor.Should().Be(75m);
        k.Cascada.Presupuesto.Should().Be(400_000_000m);
    }

    [Fact]
    public void C5_vista_global_solo_suma_las_companias_con_presupuesto_y_cuenta_las_que_no_lo_tienen()
    {
        var placas = new[] { Placa(1, A), Placa(2, B) };
        var filas = new[] { Fila(1, EstadosObligacion.Pagada, A, total: 120_000_000m), Fila(2, EstadosObligacion.Pagada, B, total: 500_000_000m) };
        var p = new PresupuestosGerenciales(new Dictionary<Guid, decimal> { [A] = 100_000_000m }, new Dictionary<Guid, int> { [A] = 1, [B] = 1 });

        var k = Kpis(filas, placas, p, null, A, B);

        k.PresupuestoProrrateado.Should().BeFalse();
        k.CompaniasSinPresupuesto.Should().Be(1);
        k.Ejecucion.Should().Be(new EjecucionDto(100_000_000m, 120_000_000m, 120m, -20_000_000m), "holgura negativa = sobregiro");
    }

    [Fact]
    public void C2_descuento_100k_pagado_200k_abierto_50k_tardio_da_capturado_100k_y_disponible_200k()
    {
        var placas = Enumerable.Range(1, 3).Select(i => Placa(i)).ToList();
        var filas = new[]
        {
            Fila(1, EstadosObligacion.Pagada) with { Descuento = 100_000m },
            Fila(2, EstadosObligacion.Abierta) with { Descuento = 200_000m },
            Fila(3, EstadosObligacion.Pagada) with { Descuento = 50_000m, Sancion = 10_000m, Intereses = 5_000m },
        };

        var k = Kpis(filas, placas);

        k.Cascada.DescuentoCapturado.Should().Be(100_000m);
        k.Cascada.DescuentoDisponible.Should().Be(200_000m);
        k.Cascada.MoraRealizada.Should().Be(15_000m);
        k.Kpis.Single(x => x.Codigo == "DESCUENTO_INFORMADO").Valor.Should().Be(100_000m);
        k.ConteoPorEstado.Should().Contain([new ConteoEstadoDto("PAGADA_CON_DESCUENTO", 1), new ConteoEstadoDto("PAGADA_CON_MORA", 1)]);
    }

    [Fact]
    public void C3_mora_de_una_abierta_da_realizada_0_y_en_curso_60k()
    {
        var filas = new[] { Fila(1, EstadosObligacion.Abierta) with { Sancion = 40_000m, Intereses = 20_000m } };

        var k = Kpis(filas, [Placa(1)]);

        k.Cascada.MoraRealizada.Should().Be(0m);
        k.Cascada.MoraEnCurso.Should().Be(60_000m);
        k.Kpis.Single(x => x.Codigo == "SOBRECOSTO_MORA").Valor.Should().Be(0m);
    }

    [Fact]
    public void C1_G4_liquidado_pleno_es_el_tax_y_la_desviacion_es_pleno_menos_pagado()
    {
        // tax 3,2 M, descuento 0,32 M → totalToPay 2,88 M; pagado 2,88 M. Segunda vigencia abierta de 1 M pleno.
        var filas = new[]
        {
            Fila(1, EstadosObligacion.Pagada, pleno: 3_200_000m, total: 2_880_000m) with { Descuento = 320_000m },
            Fila(2, EstadosObligacion.Abierta, pleno: 1_000_000m, total: 1_000_000m),
        };

        var k = Kpis(filas, [Placa(1), Placa(2)]);

        k.Cascada.LiquidadoPleno.Should().Be(4_200_000m);
        k.Cascada.Liquidado.Should().Be(3_880_000m);
        k.Cascada.Pagado.Should().Be(2_880_000m);
        k.Cascada.Pendiente.Should().Be(1_000_000m);
        k.Kpis.Single(x => x.Codigo == "DESVIACION").Valor.Should().Be(1_320_000m);
    }

    [Fact]
    public void C12_serie_mensual_acumulada_cuadra_con_el_pagado_y_los_pagos_de_otro_anio_entran_en_los_bordes()
    {
        var filas = new[]
        {
            Fila(1, EstadosObligacion.Pagada, total: 1_000_000m) with { FechaPago = new DateOnly(Anio, 3, 5), Fuente = FuentesPago.Portal },
            Fila(2, EstadosObligacion.Pagada, total: 2_000_000m) with { FechaPago = new DateOnly(Anio, 6, 20), Fuente = FuentesPago.Inferido },
            Fila(3, EstadosObligacion.Pagada, total: 500_000m) with { FechaPago = new DateOnly(Anio - 1, 12, 28), Fuente = FuentesPago.Manual },
        };

        var k = Kpis(filas, [Placa(1), Placa(2), Placa(3)]);

        k.SerieMensual.Should().HaveCount(12);
        k.SerieMensual[0].Should().Be(new MesSerieDto("2026-01", 0m, 500_000m, 500_000m, 0m));
        k.SerieMensual[2].Should().Be(new MesSerieDto("2026-03", 3_000_000m, 1_500_000m, 1_500_000m, 0m));
        k.SerieMensual[5].PagadoAcum.Should().Be(3_500_000m);
        k.SerieMensual[11].Should().Be(new MesSerieDto("2026-12", 3_000_000m, 3_500_000m, 1_500_000m, 2_000_000m));
        k.SerieMensual[11].PagadoAcum.Should().Be(k.Cascada.Pagado);
    }

    [Fact]
    public void C13_riesgo_inminente_cuenta_placas_total_y_descuento_con_la_ventana_de_cada_compania()
    {
        var filas = new[]
        {
            Fila(1, EstadosObligacion.Abierta, total: 700_000m) with { Vencimiento = Hoy.AddDays(10), Descuento = 30_000m },
            Fila(2, EstadosObligacion.Abierta, total: 300_000m) with { Vencimiento = Hoy.AddDays(25), Ventana = 30, Descuento = null },
            Fila(3, EstadosObligacion.Abierta, total: 999_000m) with { Vencimiento = Hoy.AddDays(25) },
        };

        var k = Kpis(filas, [Placa(1), Placa(2), Placa(3)]);

        k.RiesgoInminente.Should().Be(new RiesgoInminenteDto(2, 1_000_000m, 30_000m));
        k.ConteoPorEstado.Should().BeEquivalentTo([new ConteoEstadoDto("PENDIENTE_EN_VENTANA", 2), new ConteoEstadoDto("PENDIENTE", 1)]);
    }

    [Fact]
    public void C11_costo_promedio_excluye_los_null_y_se_desglosa_por_energia_y_antiguedad()
    {
        var placas = new[] { Placa(1), Placa(2, energia: AtributosVehiculo.Electrico, modelo: 2025), Placa(3) };
        var filas = new[]
        {
            Fila(1, EstadosObligacion.Pagada, pleno: 1_000_000m) with { ModeloAnio = 2020 },
            Fila(2, EstadosObligacion.Pagada, pleno: 2_000_000m) with { Energia = AtributosVehiculo.Electrico, ModeloAnio = 2025 },
            Fila(3, EstadosObligacion.Abierta, pleno: null),
        };

        var k = Kpis(filas, placas);

        k.CostoPromedio.Should().Be(1_500_000m);
        k.CostoPromedioPorEnergia.Should().BeEquivalentTo([new CostoPromedioGrupoDto("COMBUSTION", 1, 1_000_000m), new CostoPromedioGrupoDto("ELECTRICO", 1, 2_000_000m)]);
        k.CostoPromedioPorAntiguedad.Should().BeEquivalentTo([new CostoPromedioGrupoDto("0-2", 1, 2_000_000m), new CostoPromedioGrupoDto("5+", 1, 1_000_000m)]);
    }

    [Fact]
    public void C14_C18_deuda_sin_cuantificar_y_resumen_por_departamento()
    {
        var filas = new[]
        {
            Fila(1, EstadosObligacion.NoLiquidable, pleno: null, total: null),
            Fila(2, EstadosObligacion.Pagada, pleno: 2_000_000m, total: 1_800_000m) with { Departamento = "11", Descuento = 200_000m },
            Fila(3, EstadosObligacion.Abierta, pleno: 1_000_000m, total: 1_000_000m),
        };

        var k = Kpis(filas, [Placa(1), Placa(2), Placa(3)]);

        k.DeudaSinCuantificar.Should().Be(new DeudaSinCuantificarDto(1, 1));
        k.PorDepartamento.Should().Equal(
            new DepartamentoGerencialDto("11", "Bogotá D.C.", 1, 2_000_000m, 1_800_000m, 1_800_000m, 200_000m, 0m),
            new DepartamentoGerencialDto("05", "Antioquia", 2, 1_000_000m, 1_000_000m, 0m, 0m, 1_000_000m));
        k.ConteoPorEstado.Should().Contain(new ConteoEstadoDto("DEUDA_SIN_CUANTIFICAR", 1));
    }

    [Fact]
    public void Fecha_de_corte_es_la_ultima_observacion_incluida()
    {
        var filas = new[] { Fila(1, EstadosObligacion.Pagada) with { CierreEn = T.AddDays(40) } };

        var k = Kpis(filas, [Placa(1), Placa(2)]);

        k.FechaCorte.Should().Be(T.AddDays(40));
        Kpis([], []).FechaCorte.Should().BeNull();
    }

    [Theory]
    [InlineData(2026, "0-2")]
    [InlineData(2024, "0-2")]
    [InlineData(2023, "3")]
    [InlineData(2022, "4")]
    [InlineData(2021, "5+")]
    [InlineData(2005, "5+")]
    public void C17_G6_rangos_de_antiguedad_0_2_3_4_y_5_mas(int modelo, string rango)
    {
        AtributosVehiculo.RangoAntiguedad(modelo, Anio).Should().Be(rango);
        AtributosVehiculo.AniosDeRango(rango, Anio).Should().NotBeNull().And.Match<(int Desde, int Hasta)?>(r => modelo >= r!.Value.Desde && modelo <= r.Value.Hasta);
    }

    [Fact]
    public void Auditoria_diferencia_ahorro_y_mora_y_busqueda_por_departamento_o_servicio()
    {
        var ahorro = Fila(1, EstadosObligacion.Pagada, pleno: 1_000_000m, total: 900_000m);
        var mora = Fila(2, EstadosObligacion.Pagada, pleno: 1_000_000m) with { ValorPagado = 1_150_000m, Departamento = "11", Servicio = "OFICIAL" };
        var abierta = Fila(3, EstadosObligacion.Abierta);

        GerencialEndpoints.Diferencia(ahorro).Should().Be(((decimal?)100_000m, (string?)"AHORRO"));
        GerencialEndpoints.Diferencia(mora).Should().Be(((decimal?)-150_000m, (string?)"MORA"));
        GerencialEndpoints.Diferencia(abierta).Should().Be(((decimal?)null, (string?)null));
        var filas = new[] { ahorro, mora, abierta };
        GerencialEndpoints.Buscar(filas, "plc00", Deptos).Should().HaveCount(3);
        GerencialEndpoints.Buscar(filas, "bogo", Deptos).Should().ContainSingle().Which.Should().Be(mora);
        GerencialEndpoints.Buscar(filas, "11", Deptos).Should().ContainSingle();
        GerencialEndpoints.Buscar(filas, "oficial", Deptos).Should().ContainSingle();
        GerencialEndpoints.Buscar(filas, null, Deptos).Should().HaveCount(3);
    }

    [Fact]
    public void C19_C20_composicion_con_promedio_por_vehiculo_gravado_matriz_y_total_que_cuadra_con_la_cascada()
    {
        var placas = new[] { Placa(1), Placa(2), Placa(3, energia: AtributosVehiculo.Hibrido) };
        var filas = new[]
        {
            Fila(1, EstadosObligacion.Pagada, pleno: 1_000_000m), Fila(2, EstadosObligacion.Indeterminada, pleno: 9_000_000m),
            Fila(3, EstadosObligacion.Abierta, pleno: 3_000_000m) with { Energia = AtributosVehiculo.Hibrido },
        };

        var c = GerencialEndpoints.Composicion(Filtros(), filas, placas, atributos: true, Deptos);

        var comb = c.PorEnergia.Single(g => g.Clave == AtributosVehiculo.Combustion);
        comb.Should().Be(new GrupoComposicionDto("COMBUSTION", "Combustión", 2, 1, 1_000_000m, 1_000_000m));
        c.PorDepartamento.Single().Total.Should().Be(4_000_000m, "INDETERMINADA no suma (cuadra con liquidadoPleno)");
        c.MatrizServicioEnergia.Should().ContainEquivalentOf(new MatrizServicioEnergiaDto("PARTICULAR", "HIBRIDO", 1, 50_000_000m, 3_000_000m, 3_000_000m));
        c.TotalPlacas.Should().Be(3);
        GerencialEndpoints.Composicion(Filtros(), [Fila(1, EstadosObligacion.Abierta, pleno: null)], [Placa(1)], atributos: true, Deptos)
            .PorEnergia.Single().Total.Should().BeNull("un grupo sin dato es null, no 0");
    }
}
