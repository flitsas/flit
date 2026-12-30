using Flit.Tramites.Domain.Tramites.Cotizacion;
using FluentAssertions;
using Xunit;
using static Flit.Tramites.Domain.Tests.Cotizacion.CotizacionInsumosDePrueba;

namespace Flit.Tramites.Domain.Tests.Cotizacion;

/// <summary>
/// HU #15303 — comparendos: una vez por número y fallo cerrado (contrato F4a §3.4, CF-3, CF-6 y SF-23).
/// Uso de ejemplo: <c>CotizadorCompaniaCalculator.Calcular(insumos).Comparendos</c>.
/// </summary>
public sealed class CotizadorComparendosTests
{
    private static readonly ComparendosConsulta VehiculoOk = Consulta(ComparendosRol.Vehiculo, "ok");
    private static readonly ComparendosConsulta CompradorOk = Consulta(ComparendosRol.Comprador, "ok");
    private static readonly ComparendosConsulta VendedorOk = Consulta(ComparendosRol.Vendedor, "ok");

    private static CotizacionCalculada Calcular(params ComparendosConsulta[] consultas) => Calcular(Multas(consultas));

    private static CotizacionCalculada Calcular(CotizacionComparendosInsumo comparendos) =>
        CotizadorCompaniaCalculator.Calcular(Traspaso() with { Comparendos = comparendos });

    private static ComparendosConsulta Vehiculo(params ComparendoReportado[] comparendos) =>
        Consulta(ComparendosRol.Vehiculo, "warn", comparendos);

    private static ComparendoReportado C(string? numero, decimal? valor) => new(numero, valor);

    private static void DebeSumar(CotizacionCalculada resultado, long esperado)
    {
        resultado.Rubro("fines").Estado.Should().Be("calculated");
        resultado.Rubro("fines").ValorCop.Should().Be(esperado);
        resultado.TieneComparendos.Should().BeTrue();
    }

    private static void DebeQuedar(CotizacionCalculada resultado, string estado, string motivo)
    {
        resultado.Rubro("fines").Estado.Should().Be(estado);
        resultado.Rubro("fines").Motivo.Should().Be(motivo);
        resultado.Rubro("fines").ValorCop.Should().BeNull();
        resultado.TotalCop.Should().Be(1_230_000);
    }

    [Fact]
    public void TodasRespondenSinComparendos_NoAplica()
    {
        var resultado = Calcular(VehiculoOk, CompradorOk, VendedorOk);

        DebeQuedar(resultado, "not_applicable", "sin_comparendos");
        resultado.TieneComparendos.Should().BeFalse();
        resultado.Comparendos.Should().BeEmpty();
        resultado.FuentesComparendos.Should().Equal(
            new CotizacionFuenteComparendos("vehicle", "answered", null, 0, 0),
            new CotizacionFuenteComparendos("buyer", "answered", null, 0, 0),
            new CotizacionFuenteComparendos("seller", "answered", null, 0, 0));
    }

    [Fact]
    public void RespuestaOkSinDetalle_EsSinComparendos() =>
        DebeQuedar(
            Calcular(new ComparendosConsulta([ComparendosRol.Vehiculo], "ok", false, null), CompradorOk, VendedorOk),
            "not_applicable", "sin_comparendos");

    [Fact]
    public void ElMayorValorEnMedio_TambienGana()
    {
        var resultado = Calcular(
            Vehiculo(C("1", 100_000m)),
            Consulta(ComparendosRol.Comprador, "warn", C("1", 120_000m)),
            Consulta(ComparendosRol.Vendedor, "warn", C("1", 90_000m)));

        DebeSumar(resultado, 120_000);
        resultado.Comparendos.Should().Equal(new CotizacionComparendo("1", 120_000, "vehicle"));
    }

    [Fact]
    public void UnaFuenteSinValorYOtraConValor_CuentaUnaVezConElValor()
    {
        var resultado = Calcular(
            Vehiculo(C("1", null)), Consulta(ComparendosRol.Comprador, "warn", C("1", 100_000m)), VendedorOk);

        DebeSumar(resultado, 100_000);
        resultado.Comparendos.Should().Equal(new CotizacionComparendo("1", 100_000, "vehicle"));
        DebeSumar(Calcular(Vehiculo(C("1", 100_000m)), Consulta(ComparendosRol.Comprador, "warn", C("1", null)), VendedorOk), 100_000);
    }

    [Fact]
    public void Fuentes_CuentanLoSuyoAntesDeUnirlasEntreSi()
    {
        var resultado = Calcular(
            Vehiculo(C("1", 100_000m)),
            Consulta(ComparendosRol.Comprador, "warn", C("1", 120_000m), C("2", 10_000m)),
            Consulta(ComparendosRol.Comprador, "warn", C("2", 10_000m)),
            Consulta(ComparendosRol.Vendedor, "warn", C("3", null)));

        resultado.FuentesComparendos.Should().Equal(
            new CotizacionFuenteComparendos("vehicle", "answered", null, 1, 100_000),
            new CotizacionFuenteComparendos("buyer", "answered", null, 2, 130_000),
            new CotizacionFuenteComparendos("seller", "answered", null, 1, null));
    }

    [Fact]
    public void MismoNumeroEnTresFuentes_SumaUnaVez_GanaLaPrimeraFuenteYElMayorValor()
    {
        var resultado = Calcular(
            Consulta(ComparendosRol.Vendedor, "warn", C("ab 12-3", 120_000m)),
            Consulta(ComparendosRol.Comprador, "warn", C("AB-123", 90_000m), C("Z9", 10_000m)),
            Vehiculo(C("AB123", 100_000m)));

        DebeSumar(resultado, 130_000);
        resultado.TotalCop.Should().Be(1_360_000);
        resultado.Comparendos.Should().Equal(
            new CotizacionComparendo("AB123", 120_000, "vehicle"),
            new CotizacionComparendo("Z9", 10_000, "buyer"));
    }

    [Fact]
    public void SinNumero_SumaCadaUno()
    {
        var resultado = Calcular(
            Vehiculo(C(null, 50_000m), C(" - ", 50_000m)),
            Consulta(ComparendosRol.Comprador, "warn", C("", 50_000m)),
            VendedorOk);

        DebeSumar(resultado, 150_000);
        resultado.Comparendos.Should().HaveCount(3).And.OnlyContain(c => c.Numero == null);
    }

    [Fact]
    public void PersonaEnDosRoles_SusComparendosSinNumeroSumanUnaVez()
    {
        var resultado = Calcular(
            VehiculoOk,
            new ComparendosConsulta([ComparendosRol.Vendedor, ComparendosRol.Comprador], "warn", false, [C(null, 50_000m)]));

        DebeSumar(resultado, 50_000);
        resultado.Comparendos.Should().ContainSingle().Which.Fuente.Should().Be("buyer");
        resultado.FuentesComparendos.Should().OnlyContain(f => f.Estado == "answered");
    }

    [Fact]
    public void VariosCompradores_SumanTodos_YUnoFallidoDejaElRubroNoDisponible()
    {
        var uno = Consulta(ComparendosRol.Comprador, "warn", C("1", 10_000m));

        DebeSumar(Calcular(VehiculoOk, uno, Consulta(ComparendosRol.Comprador, "warn", C("2", 20_000m)), VendedorOk), 30_000);

        var conFallo = Calcular(VehiculoOk, uno, Consulta(ComparendosRol.Comprador, null), VendedorOk);
        DebeQuedar(conFallo, "unavailable", "comparendos_consulta_fallida");
        conFallo.FuentesComparendos[1].Should().Be(new CotizacionFuenteComparendos("buyer", "failed", "comparendos_consulta_fallida", null, null));
    }

    [Fact]
    public void ValorConDecimales_SeRedondeaAlPeso() =>
        DebeSumar(Calcular(Vehiculo(C("1", 100.5m), C("2", 100.5m), C("3", 100.49m), C("4", 0m)), CompradorOk, VendedorOk), 302);

    [Theory]
    [InlineData(null)]
    [InlineData("unknown")]
    [InlineData("error")]
    [InlineData("fail")]
    public void CheckDeMultasAusenteOSinDato_EsConsultaFallida(string? estado)
    {
        var resultado = Calcular(Consulta(ComparendosRol.Vehiculo, estado), CompradorOk, VendedorOk);

        DebeQuedar(resultado, "unavailable", "comparendos_consulta_fallida");
        resultado.FuentesComparendos[0].Estado.Should().Be("failed");
    }

    [Fact]
    public void FuenteQueAplicaSinConsulta_EsConsultaFallida()
    {
        DebeQuedar(Calcular(CompradorOk, VendedorOk), "unavailable", "comparendos_consulta_fallida");
        DebeQuedar(Calcular(VehiculoOk, VendedorOk), "unavailable", "comparendos_consulta_fallida");
        DebeQuedar(Calcular(VehiculoOk, CompradorOk), "unavailable", "comparendos_consulta_fallida");
    }

    [Theory]
    [InlineData(2, 1, "buyer")]
    [InlineData(1, 2, "seller")]
    public void FaltaLaConsultaDeUnaPersona_EsConsultaFallida(int compradores, int vendedores, string fuente)
    {
        var resultado = Calcular(Multas(VehiculoOk, CompradorOk, VendedorOk) with { Compradores = compradores, Vendedores = vendedores });

        DebeQuedar(resultado, "unavailable", "comparendos_consulta_fallida");
        resultado.FuentesComparendos.Should().ContainSingle(f => f.Estado == "failed").Which.Tipo.Should().Be(fuente);
    }

    [Fact]
    public void VendedorDeComparendos_NoDependeDeQueSeaNatural() =>
        CotizadorCompaniaCalculator.Calcular(Traspaso() with { VendedorNatural = true, Comparendos = Multas(VehiculoOk, CompradorOk) with { Vendedores = 0 } })
            .FuentesComparendos[2].Motivo.Should().Be("sin_vendedor");

    [Fact]
    public void ConsultaFallida_ConservaLosEncontradosSinSumarlos()
    {
        var resultado = Calcular(Vehiculo(C("1", 10_000m)), CompradorOk, Consulta(ComparendosRol.Vendedor, null));

        DebeQuedar(resultado, "unavailable", "comparendos_consulta_fallida");
        resultado.TieneComparendos.Should().BeTrue();
        resultado.Comparendos.Should().Equal(new CotizacionComparendo("1", 10_000, "vehicle"));
    }

    [Fact]
    public void SinPlaca_NoDisponible_PeroMuestraLosDelComprador()
    {
        var resultado = Calcular(new CotizacionComparendosInsumo
        {
            Inhabilitados = false,
            TienePlaca = false,
            Compradores = 1,
            Vendedores = 1,
            Consultas = [Consulta(ComparendosRol.Comprador, "warn", C("1", 10_000m)), VendedorOk],
        });

        DebeQuedar(resultado, "unavailable", "sin_placa");
        resultado.TieneComparendos.Should().BeTrue();
        resultado.Comparendos.Should().ContainSingle();
        resultado.FuentesComparendos[0].Should().Be(new CotizacionFuenteComparendos("vehicle", "not_applicable", "sin_placa", null, null));
    }

    [Fact]
    public void Inhabilitados_NoDisponibleSinFuentesNiComparendos()
    {
        var resultado = Calcular(new CotizacionComparendosInsumo
        {
            Inhabilitados = true,
            TienePlaca = false,
            Compradores = 1,
            Vendedores = 1,
            Consultas = [Vehiculo(C("1", 10_000m))],
        });

        DebeQuedar(resultado, "unavailable", "comparendos_inhabilitados");
        resultado.TieneComparendos.Should().BeFalse();
        resultado.Comparendos.Should().BeEmpty();
        resultado.FuentesComparendos.Should().HaveCount(3)
            .And.OnlyContain(f => f.Estado == "not_applicable" && f.Motivo == "comparendos_inhabilitados");
    }

    [Fact]
    public void SinVendedor_NoSumaLosSuyosNiFalla()
    {
        var resultado = CotizadorCompaniaCalculator.Calcular(Traspaso() with
        {
            Comparendos = Multas(Vehiculo(C("1", 10_000m)), CompradorOk, Consulta(ComparendosRol.Vendedor, "warn", C("2", 90_000m)))
                with
            { Vendedores = 0 },
        });

        DebeSumar(resultado, 10_000);
        resultado.FuentesComparendos[2].Should().Be(new CotizacionFuenteComparendos("seller", "not_applicable", "sin_vendedor", null, null));
    }

    [Fact]
    public void AdvertenciaSinLista_NuncaEsSinComparendos()
    {
        foreach (var lista in new IReadOnlyList<ComparendoReportado>?[] { null, [] })
        {
            var resultado = Calcular(new ComparendosConsulta([ComparendosRol.Vehiculo], "warn", false, lista), CompradorOk, VendedorOk);

            DebeQuedar(resultado, "unavailable", "comparendo_sin_valor");
            resultado.TieneComparendos.Should().BeTrue();
            resultado.FuentesComparendos[0].Should().Be(new CotizacionFuenteComparendos("vehicle", "answered", null, null, null));
        }
    }

    [Fact]
    public void RespuestaOkConLista_NoIgnoraLosComparendos() =>
        DebeSumar(Calcular(Consulta(ComparendosRol.Vehiculo, "ok", C("1", 10_000m)), CompradorOk, VendedorOk), 10_000);

    [Fact]
    public void ValorAusenteOFueraDeRango_ApareceSinValorYNoSuma()
    {
        foreach (var valor in new decimal?[] { null, -0.4m, -1m, 1_000_000_000_000m, decimal.MaxValue })
        {
            var resultado = Calcular(Vehiculo(C("1", 10_000m), C("2", valor)), CompradorOk, VendedorOk);

            DebeQuedar(resultado, "unavailable", "comparendo_sin_valor");
            resultado.TieneComparendos.Should().BeTrue();
            resultado.Comparendos.Should().Equal(
                new CotizacionComparendo("1", 10_000, "vehicle"), new CotizacionComparendo("2", null, "vehicle"));
        }
    }

    [Fact]
    public void NumeroLargoOConCaracteresDeControl_CuentaComoSinNumero()
    {
        var de40 = new string('9', 40);
        var resultado = Calcular(
            Vehiculo(C(new string('9', 500), 1_000m), C("12\u0000", 1_000m), C("12\u0000", 1_000m), C(de40, 1_000m)),
            CompradorOk,
            VendedorOk);

        DebeSumar(resultado, 4_000);
        resultado.Comparendos.Select(c => c.Numero).Should().Equal(null, null, null, de40);
    }

    [Fact]
    public void MasDe200EnTotal_EsConsultaFallidaSinLista()
    {
        var cien = Enumerable.Range(0, 100).Select(i => C($"{i}", 1m)).ToArray();

        DebeSumar(Calcular(Vehiculo(cien), Consulta(ComparendosRol.Comprador, "warn", cien), VendedorOk), 100);

        var resultado = Calcular(
            Vehiculo(cien), Consulta(ComparendosRol.Comprador, "warn", cien), Consulta(ComparendosRol.Vendedor, "warn", C("X", 1m)));
        DebeQuedar(resultado, "unavailable", "comparendos_consulta_fallida");
        resultado.Comparendos.Should().BeEmpty();
        resultado.TieneComparendos.Should().BeTrue();
        resultado.FuentesComparendos.Should().OnlyContain(f =>
            f.Estado == "failed" && f.Motivo == "comparendos_consulta_fallida" && f.Cantidad == null && f.ValorCop == null);
    }

    [Fact]
    public void MasDe200DeUnaFuente_SoloFallaLaQueLosTrajo()
    {
        var resultado = Calcular(Vehiculo([.. Enumerable.Range(0, 201).Select(i => C($"{i}", 1m))]), CompradorOk, VendedorOk);

        DebeQuedar(resultado, "unavailable", "comparendos_consulta_fallida");
        resultado.FuentesComparendos.Select(f => f.Estado).Should().Equal("failed", "answered", "answered");
    }

    [Fact]
    public void SumaPorEncimaDelMaximo_FueraDeRangoSinDesbordar()
    {
        var calcular = () => Calcular(
            Vehiculo([.. Enumerable.Range(0, 200).Select(i => C($"{i}", 999_999_999_999m))]), CompradorOk, VendedorOk);

        calcular.Should().Throw<CotizacionFueraDeRangoException>();
    }

    [Fact]
    public void ConsultaSimulada_SinPermiso_NoDisponibleYNoMuestraLosDePrueba()
    {
        var resultado = Calcular(
            Vehiculo(C("1", 10_000m)) with { Simulada = true }, Consulta(ComparendosRol.Comprador, "warn", C("2", 5_000m)), VendedorOk);

        DebeQuedar(resultado, "unavailable", "consulta_simulada");
        resultado.Comparendos.Should().Equal(new CotizacionComparendo("2", 5_000, "buyer"));
        resultado.FuentesComparendos[0].Should().Be(new CotizacionFuenteComparendos("vehicle", "failed", "consulta_simulada", null, null));
        DebeQuedar(Calcular(VehiculoOk with { Simulada = true }, CompradorOk, VendedorOk), "unavailable", "consulta_simulada");
    }

    [Fact]
    public void ConsultaSimulada_ConPermiso_CuentaConAviso()
    {
        var con = (ComparendosConsulta vehiculo) => (Traspaso() with
        {
            PermitirSimulado = true,
            Comparendos = Multas(vehiculo with { Simulada = true }, CompradorOk, VendedorOk),
        }).Rubro("fines");

        con(Vehiculo(C("1", 10_000m))).Should().Match<CotizacionRubro>(r => r.ValorCop == 10_000 && r.Aviso == "Consulta de prueba.");
        con(VehiculoOk).Should().Match<CotizacionRubro>(r => r.Motivo == "sin_comparendos" && r.Aviso == "Consulta de prueba.");
    }

    [Fact]
    public void VariosMotivos_MandaElPrimeroDeLaTabla()
    {
        var fallida = Consulta(ComparendosRol.Comprador, null);
        var simulada = VendedorOk with { Simulada = true };
        var sinValor = Vehiculo(C("1", null));

        DebeQuedar(Calcular(Multas(fallida, simulada) with { TienePlaca = false }), "unavailable", "sin_placa");
        DebeQuedar(Calcular(sinValor, fallida, simulada), "unavailable", "comparendos_consulta_fallida");
        DebeQuedar(Calcular(sinValor, CompradorOk, simulada), "unavailable", "consulta_simulada");
    }
}
