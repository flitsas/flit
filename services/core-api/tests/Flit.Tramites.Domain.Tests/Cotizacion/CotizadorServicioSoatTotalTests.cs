using System.Text.Json;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Tramites.Cotizacion;
using FluentAssertions;
using Xunit;
using static Flit.Tramites.Domain.Tests.Cotizacion.CotizacionInsumosDePrueba;

namespace Flit.Tramites.Domain.Tests.Cotizacion;

/// <summary>
/// HU #15303 — servicio FLIT, SOAT, avisos y total (contrato F4a §3.3).
/// Uso de ejemplo: <c>CotizadorCompaniaCalculator.Calcular(insumos).TotalCop</c>.
/// </summary>
public sealed class CotizadorServicioSoatTotalTests
{
    private const string Servicio = "flit_service";
    private const string Soat = "soat";

    private static readonly Guid OtraClase = Guid.Parse("0b000000-0000-7000-8000-000000000001");

    private static void DebeQuedar(CotizacionRubro rubro, string estado, string motivo)
    {
        rubro.Estado.Should().Be(estado);
        rubro.Motivo.Should().Be(motivo);
        rubro.ValorCop.Should().BeNull();
        rubro.Aviso.Should().BeNull();
        rubro.ReferenciaId.Should().BeNull();
    }

    private static CotizacionInsumos ConSoat(Func<CotizacionSoat, CotizacionSoat> cambio) =>
        Traspaso() with { Soat = cambio(SoatVencido(300_000)) };

    [Fact]
    public void Total_SumaLosCincoRubrosEnSuOrdenYGrupo()
    {
        var resultado = CotizadorCompaniaCalculator.Calcular(Traspaso() with
        {
            Comparendos = Multas(
                Consulta(ComparendosRol.Vehiculo, "warn", new ComparendoReportado("A1", 70_000m)),
                Consulta(ComparendosRol.Comprador, "ok"),
                Consulta(ComparendosRol.Vendedor, "ok")),
        });

        resultado.Rubros.Select(r => (r.Concepto, r.Grupo, r.Etiqueta, r.Fuente, r.ValorCop)).Should().Equal(
            ("organism", "procedure_cost", "Organismo de tránsito", "Tarifario del organismo", 350_000),
            ("retention", "procedure_cost", "Retención en la fuente", "Fasecolda y valor de venta", 500_000),
            ("flit_service", "procedure_cost", "Servicio FLIT", "Servicio FLIT", 80_000),
            ("soat", "enable_procedure", "Renovación del SOAT", "Tabla SOAT", 300_000),
            ("fines", "enable_procedure", "Comparendos", "Consulta de comparendos", 70_000));
        resultado.Rubros.Should().OnlyContain(r => r.Estado == "calculated" && r.Motivo == null && r.Aviso == null);
        resultado.TotalCop.Should().Be(1_300_000);
    }

    [Theory]
    [InlineData(ProcedureFamily.Matriculas)]
    [InlineData(ProcedureFamily.Otros)]
    public void Total_OtrasFamilias_SinRetencion(ProcedureFamily familia)
    {
        var resultado = CotizadorCompaniaCalculator.Calcular(Traspaso() with { Familia = familia });

        resultado.TotalCop.Should().Be(730_000);
        resultado.Rubros.Should().HaveCount(5);
    }

    [Fact]
    public void Total_NadaCalculable_EsCeroConLosCincoRubros()
    {
        var resultado = CotizadorCompaniaCalculator.Calcular(NadaCalculable());

        resultado.TotalCop.Should().Be(0);
        resultado.Rubros.Should().HaveCount(5).And.OnlyContain(r => r.Estado == "unavailable" && r.Motivo != null);
    }

    [Fact]
    public void Total_SoloSumaLoCalculable() =>
        CotizadorCompaniaCalculator.Calcular(NadaCalculable() with { ServicioFlit = new CotizacionTarifa(80_000) })
            .TotalCop.Should().Be(80_000);

    [Fact]
    public void Total_PorEncimaDelMaximo_FueraDeRango()
    {
        var calcular = (long servicio) => CotizadorCompaniaCalculator.Calcular(ConOrganismo(o => o with { Fila = null }) with
        {
            Avaluos = [],
            ServicioFlit = new CotizacionTarifa(servicio),
            Soat = SoatVencido(1),
        });

        calcular(999_999_999_998).TotalCop.Should().Be(999_999_999_999);
        calcular.Invoking(c => c(999_999_999_999)).Should().Throw<CotizacionFueraDeRangoException>();
        calcular.Invoking(c => c(long.MaxValue)).Should().Throw<CotizacionFueraDeRangoException>();
    }

    [Fact]
    public void Servicio_ConTarifa_GuardaLaFilaUsada()
    {
        var rubro = Traspaso().Rubro(Servicio);

        rubro.ValorCop.Should().Be(80_000);
        rubro.ReferenciaId.Should().Be(TarifaServicio);
    }

    [Fact]
    public void Servicio_EnCero_EsCalculado()
    {
        var rubro = (Traspaso() with { ServicioFlit = new CotizacionTarifa(0) }).Rubro(Servicio);

        rubro.Estado.Should().Be("calculated");
        rubro.ValorCop.Should().Be(0);
        rubro.Motivo.Should().BeNull();
    }

    [Fact]
    public void Servicio_SinTarifa_NoDisponible()
    {
        DebeQuedar((Traspaso() with { ServicioFlit = null }).Rubro(Servicio), "unavailable", "servicio_flit_sin_tarifa");
        DebeQuedar((Traspaso() with { ServicioFlit = new CotizacionTarifa(-1) }).Rubro(Servicio), "unavailable", "servicio_flit_sin_tarifa");
    }

    [Fact]
    public void Soat_Vencido_SumaLaRenovacion()
    {
        var rubro = Traspaso().Rubro(Soat);

        rubro.Estado.Should().Be("calculated");
        rubro.ValorCop.Should().Be(300_000);
        rubro.ReferenciaId.Should().Be(TarifaSoat);
    }

    [Theory]
    [InlineData("ok")]
    [InlineData("OK")]
    public void Soat_Vigente_NoAplica(string estado)
    {
        var insumos = ConSoat(s => s with { EstadoCheck = estado });

        DebeQuedar(insumos.Rubro(Soat), "not_applicable", "soat_vigente");
        CotizadorCompaniaCalculator.Calcular(insumos).TotalCop.Should().Be(930_000);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("unknown", true)]
    [InlineData("warn", true)]
    [InlineData("error", true)]
    [InlineData("fail", false)]
    public void Soat_SinVigenciaDeterminable_NoDisponible(string? estado, bool tieneRegistro) =>
        DebeQuedar(ConSoat(s => s with { EstadoCheck = estado, TieneRegistro = tieneRegistro }).Rubro(Soat),
            "unavailable", "soat_sin_vigencia");

    [Fact]
    public void Soat_VencidoSinClase_NoDisponible()
    {
        DebeQuedar((Traspaso() with { ClaseRunt = null, ClaseCanonicaId = null }).Rubro(Soat), "unavailable", "clase_runt_ausente");
        DebeQuedar((Traspaso() with { ClaseCanonicaId = null }).Rubro(Soat), "unavailable", "clase_sin_mapeo");
    }

    [Theory]
    [InlineData("ok", "not_applicable", "soat_vigente")]
    [InlineData("unknown", "unavailable", "soat_sin_vigencia")]
    [InlineData("fail", "unavailable", "clase_runt_ausente")]
    public void Soat_SinClase_MandaPrimeroLaVigencia(string estado, string esperado, string motivo) =>
        DebeQuedar((ConSoat(s => s with { EstadoCheck = estado, EstadoTarifa = CotizacionSoatTarifaEstado.SinCilindraje }) with
        {
            ClaseRunt = null,
            ClaseCanonicaId = null,
        }).Rubro(Soat), esperado, motivo);

    [Theory]
    [InlineData(CotizacionSoatTarifaEstado.SinCilindraje, "cilindraje_no_disponible")]
    [InlineData(CotizacionSoatTarifaEstado.SinTramo, "cilindraje_sin_tramo")]
    [InlineData(CotizacionSoatTarifaEstado.SinTarifa, "soat_sin_tarifa")]
    public void Soat_VencidoSinPrima_NoDisponible(CotizacionSoatTarifaEstado estado, string motivo) =>
        DebeQuedar(ConSoat(s => s with { EstadoTarifa = estado }).Rubro(Soat), "unavailable", motivo);

    [Fact]
    public void Soat_PrimaDisponibleSinValorValido_NoDisponible()
    {
        DebeQuedar(ConSoat(s => s with { Tarifa = null }).Rubro(Soat), "unavailable", "soat_sin_tarifa");
        DebeQuedar(ConSoat(s => s with { Tarifa = new CotizacionTarifa(0) }).Rubro(Soat), "unavailable", "soat_sin_tarifa");
    }

    [Theory]
    [InlineData("ok")]
    [InlineData("fail")]
    public void Soat_VehiculoSimulado_SoloCuentaConPermisoYAviso(string estado)
    {
        var simulado = ConSoat(s => s with { EstadoCheck = estado }) with { VehiculoSimulado = true };

        DebeQuedar(simulado.Rubro(Soat), "unavailable", "consulta_simulada");
        (simulado with { PermitirSimulado = true }).Rubro(Soat).Aviso.Should().Be("Consulta de prueba.");
    }

    [Theory]
    [InlineData("150", 150)]
    [InlineData("99999", 99_999)]
    [InlineData("1.600", 1600)]
    [InlineData("12,500", 12_500)]
    [InlineData("1600.0", 1600)]
    [InlineData("1598,00", 1598)]
    public void Cilindraje_Legible(string texto, int esperado) => CilindrajeSoat.Leer(texto).Should().Be(esperado);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("000")]
    [InlineData("0.0")]
    [InlineData("0.000")]
    [InlineData("100000")]
    [InlineData("1600 cc")]
    [InlineData("1600.5")]
    [InlineData("123.456")]
    [InlineData("-150")]
    [InlineData("150\n")]
    [InlineData("١٥٠")]
    [InlineData("NO REGISTRA")]
    public void Cilindraje_Ilegible(string? texto) => CilindrajeSoat.Leer(texto).Should().BeNull();

    [Fact]
    public void Avisos_ImpuestoYCobros_NoSuman()
    {
        var deLaClase = Cobro("Estampilla", Clase);
        var general = Cobro("Papelería", null);
        var sinAvisos = CotizadorCompaniaCalculator.Calcular(Traspaso());
        var conAvisos = CotizadorCompaniaCalculator.Calcular(ConOrganismo(o => o with
        {
            CobraImpuestoOSemaforizacion = true,
            CobrosAdicionales = [deLaClase, general, Cobro("Otra clase", OtraClase)],
        }));

        sinAvisos.CobraImpuestoOSemaforizacion.Should().BeFalse();
        conAvisos.CobraImpuestoOSemaforizacion.Should().BeTrue();
        conAvisos.CobrosAdicionales.Should().Equal(deLaClase, general);
        conAvisos.TotalCop.Should().Be(sinAvisos.TotalCop).And.Be(1_230_000);
    }

    [Fact]
    public void Avisos_CobrosConTopeDe200() =>
        CotizadorCompaniaCalculator.Calcular(ConOrganismo(o => o with
        {
            CobrosAdicionales = [.. Enumerable.Range(0, 201).Select(i => Cobro($"C{i}", null))],
        })).CobrosAdicionales.Should().HaveCount(200);

    [Fact]
    public void Matriz_MarcaSoloLaCeldaCotizada()
    {
        var otroTipo = Guid.NewGuid();
        var matriz = new CotizacionMatriz(
            [new CotizacionMatrizClase(Clase, "CARRO", "Carro"), new CotizacionMatrizClase(OtraClase, "MOTO", "Moto")],
            [
                new CotizacionMatrizFila(TipoTramite, "Traspaso", [new(Clase, 350_000), new(OtraClase, 120_000, Usada: true)]),
                new CotizacionMatrizFila(otroTipo, "Prenda", [new(Clase, 90_000)]),
            ]);
        var insumos = ConOrganismo(o => o with { Matriz = matriz });

        Usadas(insumos).Should().Equal((TipoTramite, Clase));
        Usadas(insumos with { Organismo = insumos.Organismo with { Fila = null } }).Should().BeEmpty();
        CotizadorCompaniaCalculator.Calcular(Traspaso()).Matriz.Should().BeNull();

        static IEnumerable<(Guid, Guid)> Usadas(CotizacionInsumos i) =>
            CotizadorCompaniaCalculator.Calcular(i).Matriz!.Filas
                .SelectMany(f => f.Celdas.Where(c => c.Usada).Select(c => (f.TipoTramiteId, c.ClaseId)));
    }

    [Fact]
    public void Resultado_SoloLaListaDeComparendosLlevaElNumero()
    {
        var resultado = CotizadorCompaniaCalculator.Calcular(Traspaso() with
        {
            TiposDocumentoVendedores = ["CENTINELA"],
            Comparendos = Multas(
                Consulta(ComparendosRol.Vehiculo, "warn", new ComparendoReportado("CENTINELA", 70_000m)),
                Consulta(ComparendosRol.Comprador, "ok"),
                Consulta(ComparendosRol.Vendedor, "ok")),
        });

        resultado.Comparendos.Should().ContainSingle().Which.Numero.Should().Be("CENTINELA");
        JsonSerializer.Serialize(resultado with { Comparendos = [] }).Should().NotContain("CENTINELA");
        resultado.Comparendos[0].ToString().Should().NotContain("CENTINELA");
        new ComparendoReportado("CENTINELA", 1m).ToString().Should().NotContain("CENTINELA");
    }

    private static CotizacionCobroAdicional Cobro(string concepto, Guid? clase) =>
        new(concepto, "SI", "TODOS", clase, "FIJO", 25_000, null);

    private static CotizacionInsumos ConOrganismo(Func<CotizacionOrganismo, CotizacionOrganismo> cambio)
    {
        var insumos = Traspaso();
        return insumos with { Organismo = cambio(insumos.Organismo) };
    }

    private static CotizacionInsumos NadaCalculable() => Traspaso() with
    {
        ClaseRunt = null,
        ClaseCanonicaId = null,
        Avaluos = [],
        ServicioFlit = null,
        Soat = new CotizacionSoat { EstadoCheck = null, TieneRegistro = false, EstadoTarifa = CotizacionSoatTarifaEstado.SinCilindraje },
        Comparendos = new CotizacionComparendosInsumo { Inhabilitados = false, TienePlaca = false, Consultas = [] },
    };
}
