using System.Text.Json;
using Flit.Tramites.Application.UseCases.Avaluos;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Tramites.Cotizacion;
using FluentAssertions;
using Xunit;
using static Flit.Tramites.Domain.Tests.Cotizacion.CotizacionInsumosDePrueba;

namespace Flit.Tramites.Domain.Tests.Cotizacion;

/// <summary>
/// HU #15302 — rubro organismo y retención (contrato F4a §3.3).
/// Uso de ejemplo: <c>CotizadorCompaniaCalculator.Calcular(insumos).Rubros</c>.
/// </summary>
public sealed class CotizadorOrganismoRetencionTests
{
    private const string Organismo = "organism";
    private const string Retencion = "retention";

    private static void DebeQuedar(CotizacionRubro rubro, string estado, string motivo)
    {
        rubro.Estado.Should().Be(estado);
        rubro.Motivo.Should().Be(motivo);
        rubro.ValorCop.Should().BeNull();
        rubro.ReferenciaId.Should().BeNull();
    }

    [Fact]
    public void Organismo_ConFilaCotizable_EsElTotalDeLaFila()
    {
        var resultado = CotizadorCompaniaCalculator.Calcular(Traspaso());

        resultado.Rubro(Organismo).Should().Be(new CotizacionRubro(
            "organism", "procedure_cost", "Organismo de tránsito", "Tarifario del organismo",
            "calculated", 350_000, null, null, FilaOrganismo));
        resultado.DesgloseOrganismo.Should().Equal(new CotizacionConceptoOrganismo("Derechos", 350_000));
        resultado.AnioTarifas.Should().Be(2026);
    }

    [Theory]
    [InlineData("AUTOMOVIL", 1, 350_000L)]
    [InlineData("MOTOCICLETA", 1, 120_000L)]
    [InlineData("AUTOMOVIL", 2, 410_000L)]
    public void Organismo_OtraClaseUOtroOrganismo_CambiaElValor(string clase, int organismo, long esperado)
    {
        var tarifario = new Dictionary<(string, int), long>
        {
            [("AUTOMOVIL", 1)] = 350_000,
            [("MOTOCICLETA", 1)] = 120_000,
            [("AUTOMOVIL", 2)] = 410_000,
        };
        var insumos = Traspaso() with
        {
            ClaseRunt = clase,
            Organismo = new CotizacionOrganismo { Id = Guid.NewGuid(), AnioExiste = true, Fila = Fila(tarifario[(clase, organismo)]) },
        };

        insumos.Rubro(Organismo).ValorCop.Should().Be(esperado);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void Organismo_SinClaseEnElRunt_NoDisponible(string? claseRunt) =>
        DebeQuedar((Traspaso() with { ClaseRunt = claseRunt, ClaseCanonicaId = null }).Rubro(Organismo),
            "unavailable", "clase_runt_ausente");

    [Fact]
    public void Organismo_ClaseSinMapeo_NoDisponible() =>
        DebeQuedar((Traspaso() with { ClaseCanonicaId = null }).Rubro(Organismo), "unavailable", "clase_sin_mapeo");

    [Fact]
    public void Organismo_SinResolverONoHabilitado_NoDisponible() =>
        DebeQuedar(ConOrganismo(o => o with { Id = null }).Rubro(Organismo), "unavailable", "organismo_no_identificado");

    [Fact]
    public void Organismo_SinElAnio_NoDisponible() =>
        DebeQuedar(ConOrganismo(o => o with { AnioExiste = false }).Rubro(Organismo), "unavailable", "anio_sin_tarifario");

    [Fact]
    public void Organismo_SinFila_NoDisponibleYSinDesglose()
    {
        var resultado = CotizadorCompaniaCalculator.Calcular(ConOrganismo(o => o with { Fila = null }));

        DebeQuedar(resultado.Rubro(Organismo), "unavailable", "tarifa_organismo_no_encontrada");
        resultado.DesgloseOrganismo.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void Organismo_TotalVacioOCero_NoDisponibleYSinDesglose(long? total)
    {
        var resultado = CotizadorCompaniaCalculator.Calcular(ConOrganismo(o => o with { Fila = Fila(total) }));

        DebeQuedar(resultado.Rubro(Organismo), "unavailable", "tarifa_organismo_no_encontrada");
        resultado.DesgloseOrganismo.Should().BeEmpty();
    }

    [Fact]
    public void Organismo_VariosMotivos_MandaElPrimeroDeLaTabla()
    {
        var sinNada = new CotizacionOrganismo { Id = null, AnioExiste = false, Fila = null };

        (Traspaso() with { ClaseRunt = null, ClaseCanonicaId = null, Organismo = sinNada }).Rubro(Organismo).Motivo.Should().Be("clase_runt_ausente");
        (Traspaso() with { ClaseCanonicaId = null, Organismo = sinNada }).Rubro(Organismo).Motivo.Should().Be("clase_sin_mapeo");
        (Traspaso() with { Organismo = sinNada }).Rubro(Organismo).Motivo.Should().Be("organismo_no_identificado");
        ConOrganismo(o => o with { AnioExiste = false, Fila = null }).Rubro(Organismo).Motivo.Should().Be("anio_sin_tarifario");
    }

    [Fact]
    public void Organismo_FilaPorRevisar_CotizaConAviso()
    {
        var rubro = ConOrganismo(o => o with { Fila = Fila(350_000, porRevisar: true) }).Rubro(Organismo);

        rubro.Estado.Should().Be("calculated");
        rubro.ValorCop.Should().Be(350_000);
        rubro.Aviso.Should().Be("Esta tarifa está marcada para revisar.");
    }

    [Fact]
    public void Organismo_PorEncimaDelMaximo_FueraDeRango()
    {
        // Sin los demás rubros, para que el máximo lo alcance solo el organismo.
        var calcular = (long total) => (ConOrganismo(o => o with { Fila = Fila(total) }) with
        {
            Avaluos = [],
            ServicioFlit = null,
            Soat = SoatVencido(0),
        }).Rubro(Organismo);

        calcular(999_999_999_999).ValorCop.Should().Be(999_999_999_999);
        calcular.Invoking(c => c(1_000_000_000_000)).Should().Throw<CotizacionFueraDeRangoException>();
        calcular.Invoking(c => c(long.MaxValue)).Should().Throw<CotizacionFueraDeRangoException>();
    }

    [Theory]
    [InlineData(60_000_000, 50_000_000, 600_000, false)]
    [InlineData(40_000_000, 50_000_000, 500_000, true)]
    [InlineData(50_000_000, 50_000_000, 500_000, false)]
    public void Retencion_EsElUnoPorCientoDeLaMayor(long venta, long avaluo, long esperado, bool ventaMenor)
    {
        var resultado = CotizadorCompaniaCalculator.Calcular(Traspaso() with { ValorVenta = venta, Avaluos = Fasecolda(avaluo) });

        resultado.Rubro(Retencion).Should().Be(new CotizacionRubro(
            "retention", "procedure_cost", "Retención en la fuente", "Fasecolda y valor de venta",
            "calculated", esperado, null, null, null));
        resultado.VentaCop.Should().Be(venta);
        resultado.AvaluoCop.Should().Be(avaluo);
        resultado.VentaMenorAlAvaluo.Should().Be(ventaMenor);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(49, 0)]
    [InlineData(50, 1)]
    [InlineData(149, 1)]
    [InlineData(150, 2)]
    [InlineData(250, 3)]
    [InlineData(35_345_650, 353_457)]
    [InlineData(999_999_999_949, 9_999_999_999)]
    [InlineData(999_999_999_999, 10_000_000_000)]
    public void Retencion_RedondeaAlPesoConLaMitadHaciaArriba(long mayor, long esperado) =>
        (Traspaso() with { ValorVenta = mayor, Avaluos = Fasecolda(1) }).Rubro(Retencion).ValorCop.Should().Be(esperado);

    [Fact]
    public void Retencion_RedondeaPrimeroLaVentaYLuegoElPorcentaje()
    {
        var resultado = CotizadorCompaniaCalculator.Calcular(Traspaso() with { ValorVenta = 49.5m, Avaluos = Fasecolda(1) });

        resultado.VentaCop.Should().Be(50);
        resultado.Rubro(Retencion).ValorCop.Should().Be(1);
    }

    [Theory]
    [InlineData(ProcedureFamily.Matriculas)]
    [InlineData(ProcedureFamily.Otros)]
    public void Retencion_FueraDeTraspaso_NoAplicaPeroSiAvisaVentaMenor(ProcedureFamily familia)
    {
        var resultado = CotizadorCompaniaCalculator.Calcular(Traspaso() with { Familia = familia });

        DebeQuedar(resultado.Rubro(Retencion), "not_applicable", "no_es_traspaso");
        resultado.VentaMenorAlAvaluo.Should().BeTrue();
    }

    [Fact]
    public void Retencion_SinVendedor_NoAplica() =>
        DebeQuedar((Traspaso() with { VendedorNatural = CotizadorCompaniaCalculator.HayVendedorNatural([]) }).Rubro(Retencion), "not_applicable", "sin_vendedor");

    [Fact]
    public void Retencion_TodosLosVendedoresConNit_NoAplica() =>
        DebeQuedar((Traspaso() with { VendedorNatural = CotizadorCompaniaCalculator.HayVendedorNatural(["NIT", " nit "]) }).Rubro(Retencion),
            "not_applicable", "vendedor_juridico");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Retencion_VendedorSinTipoDeDocumento_CuentaComoNatural(string? documento) =>
        (Traspaso() with { VendedorNatural = CotizadorCompaniaCalculator.HayVendedorNatural([documento]) }).Rubro(Retencion).ValorCop.Should().Be(500_000);

    [Theory]
    [InlineData("CC")]
    [InlineData("CE")]
    [InlineData("PAS")]
    public void Retencion_BastaUnVendedorNatural_SobreLaBaseCompleta(string documento) =>
        (Traspaso() with { VendedorNatural = CotizadorCompaniaCalculator.HayVendedorNatural(["NIT", documento]) }).Rubro(Retencion).ValorCop.Should().Be(500_000);

    public static TheoryData<string, long?, string> AvaluosNoUsables() => new()
    {
        { "fasecolda", null, "error" },
        { "fasecolda", null, "no_data" },
        { "fasecolda", 50_000_000, "error" },
        { "fasecolda", null, "ok" },
        { "fasecolda", 0, "ok" },
        { "fasecolda", -1, "ok" },
        { "fasecolda", 1_000_000_000_000, "ok" },
        { "base_gravable", 50_000_000, "ok" },
        { "mercado_libre", 50_000_000, "ok" },
    };

    [Theory]
    [MemberData(nameof(AvaluosNoUsables))]
    public void Retencion_SinAvaluoUsableDeFasecolda_NoDisponible(string fuente, long? valor, string estado)
    {
        var resultado = CotizadorCompaniaCalculator.Calcular(Traspaso() with
        {
            Avaluos = [new AvaluoResult(fuente, estado, valor, "COP", null, null)],
        });

        DebeQuedar(resultado.Rubro(Retencion), "unavailable", "avaluo_no_disponible");
        resultado.AvaluoCop.Should().BeNull();
        resultado.VentaMenorAlAvaluo.Should().BeFalse();
    }

    [Fact]
    public void Retencion_SinRespuestaDeAvaluo_NoDisponible() =>
        DebeQuedar((Traspaso() with { Avaluos = [] }).Rubro(Retencion), "unavailable", "avaluo_no_disponible");

    [Fact]
    public void Retencion_ConVariasFuentes_SoloCuentaFasecolda() =>
        CotizadorCompaniaCalculator.Calcular(Traspaso() with
        {
            Avaluos = [AvaluoResult.Ok("mercado_libre", 90_000_000), AvaluoResult.Ok("Fasecolda", 45_000_000)],
        }).AvaluoCop.Should().Be(45_000_000);

    [Fact]
    public void Retencion_SinVentaOVentaCero_NoDisponible_YDistingueCeroDeAusencia()
    {
        var sinVenta = CotizadorCompaniaCalculator.Calcular(Traspaso() with { ValorVenta = null });
        var ventaCero = CotizadorCompaniaCalculator.Calcular(Traspaso() with { ValorVenta = 0m });

        DebeQuedar(sinVenta.Rubro(Retencion), "unavailable", "venta_no_registrada");
        DebeQuedar(ventaCero.Rubro(Retencion), "unavailable", "venta_no_registrada");
        sinVenta.VentaCop.Should().BeNull();
        ventaCero.VentaCop.Should().Be(0);
        sinVenta.VentaMenorAlAvaluo.Should().BeFalse();
        ventaCero.VentaMenorAlAvaluo.Should().BeFalse();
    }

    [Fact]
    public void Retencion_VariosMotivos_MandaElPrimeroDeLaTabla()
    {
        var sinNada = Traspaso() with { Avaluos = [], ValorVenta = null };

        sinNada.Rubro(Retencion).Motivo.Should().Be("avaluo_no_disponible");
        (sinNada with { VendedorNatural = false }).Rubro(Retencion).Motivo.Should().Be("vendedor_juridico");
        (sinNada with { VendedorNatural = CotizadorCompaniaCalculator.HayVendedorNatural([]) }).Rubro(Retencion).Motivo.Should().Be("sin_vendedor");
        (sinNada with { VendedorNatural = null, Familia = ProcedureFamily.Otros }).Rubro(Retencion).Motivo.Should().Be("no_es_traspaso");
    }

    [Fact]
    public void Venta_PorEncimaDelMaximo_FueraDeRangoEnCualquierFamilia()
    {
        CotizadorCompaniaCalculator.NormalizarVenta(999_999_999_999.4m).Should().Be(999_999_999_999);
        CotizadorCompaniaCalculator.NormalizarVenta(50.5m).Should().Be(51);
        CotizadorCompaniaCalculator.NormalizarVenta(null).Should().BeNull();
        CotizadorCompaniaCalculator.NormalizarVenta(-5m).Should().BeNull();

        foreach (var venta in new[] { 999_999_999_999.5m, decimal.MaxValue })
        {
            var calcular = () => CotizadorCompaniaCalculator.Calcular(Traspaso() with { Familia = ProcedureFamily.Matriculas, ValorVenta = venta });
            calcular.Should().Throw<CotizacionFueraDeRangoException>().Which.Message.Should().NotContain("9");
        }
    }

    [Theory]
    [InlineData("2026-12-31T23:30:00-05:00", 2026)]
    [InlineData("2027-01-01T04:30:00Z", 2026)]
    [InlineData("2027-01-01T00:30:00-05:00", 2027)]
    [InlineData("2027-01-01T05:00:00Z", 2027)]
    public void Anio_EsElDeBogota(string instante, int esperado) =>
        CotizadorCompaniaCalculator.AnioTarifario(DateTimeOffset.Parse(instante, System.Globalization.CultureInfo.InvariantCulture))
            .Should().Be(esperado);

    [Fact]
    public void Anio_TarifasDeOtroAnio_NoSeCalcula()
    {
        var calcular = () => CotizadorCompaniaCalculator.Calcular(Traspaso() with { AnioTarifas = 2025 });

        calcular.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void VehiculoSimulado_SinPermiso_NoSumaOrganismoNiRetencion()
    {
        var insumos = Traspaso() with { VehiculoSimulado = true };
        var resultado = CotizadorCompaniaCalculator.Calcular(insumos);

        DebeQuedar(resultado.Rubro(Organismo), "unavailable", "consulta_simulada");
        DebeQuedar(resultado.Rubro(Retencion), "unavailable", "consulta_simulada");
        resultado.DesgloseOrganismo.Should().BeEmpty();
    }

    [Fact]
    public void VehiculoSimulado_ConPermiso_SumaConAviso()
    {
        var resultado = CotizadorCompaniaCalculator.Calcular(ConOrganismo(o => o with { Fila = Fila(350_000, porRevisar: true) }) with
        {
            VehiculoSimulado = true,
            PermitirSimulado = true,
        });

        resultado.Rubro(Organismo).ValorCop.Should().Be(350_000);
        resultado.Rubro(Organismo).Aviso.Should()
            .Be("Esta tarifa está marcada para revisar. Consulta de prueba.");
        resultado.Rubro(Retencion).Aviso.Should().Be("Consulta de prueba.");
    }

    [Fact]
    public void Resultado_NoCopiaElMensajeDelProveedor()
    {
        var resultado = CotizadorCompaniaCalculator.Calcular(Traspaso() with
        {
            Avaluos = [AvaluoResult.Ok("fasecolda", 50_000_000) with { Message = "CENTINELA-MENSAJE" }],
        });

        JsonSerializer.Serialize(resultado).Should().NotContain("CENTINELA");
    }

    private static CotizacionInsumos ConOrganismo(Func<CotizacionOrganismo, CotizacionOrganismo> cambio)
    {
        var insumos = Traspaso();
        return insumos with { Organismo = cambio(insumos.Organismo) };
    }
}
