using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Tramites.Cotizacion;
using FluentAssertions;
using Xunit;
using static Flit.Tramites.Domain.Tests.Cotizacion.CotizacionInsumosDePrueba;

namespace Flit.Tramites.Domain.Tests.Cotizacion;

/// <summary>
/// HU #15310 — lo que cambia en el cálculo cuando no hay trámite: un dato que no se pidió no se toma por un dato que no
/// existe (contrato F6 §3.3).
/// </summary>
public sealed class CotizadorSimulacionTests
{
    private static readonly ComparendoReportado Multa = new("A1", 10_000m);

    private static CotizacionInsumos Simulacion(
        ProcedureFamily familia = ProcedureFamily.Traspaso, int compradores = 1, int vendedores = 1, params ComparendosConsulta[] consultas) =>
        Traspaso() with
        {
            EsSimulacion = true,
            Familia = familia,
            Comparendos = new CotizacionComparendosInsumo
            {
                Inhabilitados = false,
                TienePlaca = true,
                Compradores = compradores,
                Vendedores = vendedores,
                Consultas = consultas,
            },
        };

    [Theory]
    [InlineData(true, "organismo_no_habilitado")]
    [InlineData(false, "organismo_no_identificado")]
    public void Organismo_DistingueNoHabilitadoDeNoIdentificado(bool noHabilitado, string motivo)
    {
        var insumos = Traspaso() with { EsSimulacion = true, Organismo = new CotizacionOrganismo { Id = null, AnioExiste = true, Fila = null, NoHabilitado = noHabilitado } };

        var rubro = insumos.Rubro("organism");

        rubro.Estado.Should().Be("unavailable");
        rubro.Motivo.Should().Be(motivo);
    }

    [Theory]
    [InlineData(true, null, "unavailable", "vendedor_no_informado")]
    [InlineData(false, null, "not_applicable", "sin_vendedor")]
    [InlineData(true, false, "not_applicable", "vendedor_juridico")]
    [InlineData(true, true, "calculated", null)]
    public void Retencion_SegunLoQueSeSabeDelVendedor(bool simulacion, bool? natural, string estado, string? motivo)
    {
        var rubro = (Traspaso() with { EsSimulacion = simulacion, VendedorNatural = natural }).Rubro("retention");

        rubro.Estado.Should().Be(estado);
        rubro.Motivo.Should().Be(motivo);
    }

    [Theory]
    [InlineData(0, 1, "No incluye los comparendos del comprador: no se indicó su documento.")]
    [InlineData(1, 0, "No incluye los comparendos del vendedor: no se indicó su documento.")]
    [InlineData(0, 0, "No incluye los comparendos del comprador ni del vendedor: no se indicaron sus documentos.")]
    public void Comparendos_SumaLosConsultadosYAdvierteQuienFalta(int compradores, int vendedores, string aviso)
    {
        List<ComparendosConsulta> consultas = [Consulta(ComparendosRol.Vehiculo, "warn", Multa)];
        if (compradores > 0)
            consultas.Add(Consulta(ComparendosRol.Comprador, "ok"));
        if (vendedores > 0)
            consultas.Add(Consulta(ComparendosRol.Vendedor, "ok"));

        var calculada = CotizadorCompaniaCalculator.Calcular(Simulacion(compradores: compradores, vendedores: vendedores, consultas: [.. consultas]));

        var rubro = calculada.Rubro("fines");
        rubro.Estado.Should().Be("calculated");
        rubro.ValorCop.Should().Be(10_000);
        rubro.Aviso.Should().Be(aviso);
        calculada.TieneComparendos.Should().BeTrue();
        foreach (var (tipo, cuantos) in new[] { ("buyer", compradores), ("seller", vendedores) })
        {
            calculada.FuentesComparendos.Single(f => f.Tipo == tipo).Should().Be(cuantos > 0
                ? new CotizacionFuenteComparendos(tipo, "answered", null, 0, 0)
                : new CotizacionFuenteComparendos(tipo, "not_requested", "documento_no_informado", null, null));
        }
    }

    [Theory]
    [InlineData(ProcedureFamily.Otros)]
    [InlineData(ProcedureFamily.Matriculas)]
    public void Comparendos_FueraDeTraspaso_LaPersonaEsElPropietarioYNoHayVendedor(ProcedureFamily familia)
    {
        var calculada = CotizadorCompaniaCalculator.Calcular(
            Simulacion(familia, compradores: 0, vendedores: 0, Consulta(ComparendosRol.Vehiculo, "warn", Multa)));

        calculada.Rubro("fines").Aviso.Should().Be("No incluye los comparendos del propietario: no se indicó su documento.");
        calculada.FuentesComparendos.Single(f => f.Tipo == "seller").Estado.Should().Be("not_applicable");
    }

    [Fact]
    public void Comparendos_SinDocumentoYSinHallazgos_NuncaDiceSinComparendos()
    {
        var calculada = CotizadorCompaniaCalculator.Calcular(
            Simulacion(compradores: 0, consultas: [Consulta(ComparendosRol.Vehiculo, "ok"), Consulta(ComparendosRol.Vendedor, "ok")]));

        var rubro = calculada.Rubro("fines");
        rubro.Estado.Should().Be("unavailable");
        rubro.Motivo.Should().Be("documento_no_informado");
        rubro.ValorCop.Should().BeNull();
        calculada.TieneComparendos.Should().BeFalse();
    }

    [Fact]
    public void Comparendos_SiUnaConsultaFalla_ElRubroNoSeCalcula()
    {
        var rubro = Simulacion(compradores: 0, consultas: [Consulta(ComparendosRol.Vehiculo, "warn", Multa), Consulta(ComparendosRol.Vendedor, null)])
            .Rubro("fines");

        rubro.Estado.Should().Be("unavailable");
        rubro.Motivo.Should().Be("comparendos_consulta_fallida");
    }

    [Fact]
    public void Comparendos_DePrueba_ConservaLosDosAvisos()
    {
        var insumos = Simulacion(compradores: 0, consultas:
            [Consulta(ComparendosRol.Vehiculo, "warn", Multa) with { Simulada = true }, Consulta(ComparendosRol.Vendedor, "ok")]) with
        { PermitirSimulado = true };

        insumos.Rubro("fines").Aviso.Should().Be("No incluye los comparendos del comprador: no se indicó su documento. Consulta de prueba.");
    }

    [Fact]
    public void Comparendos_EnUnTramite_SinCompradorSigueFallando()
    {
        var insumos = Simulacion(compradores: 0, consultas: [Consulta(ComparendosRol.Vehiculo, "warn", Multa), Consulta(ComparendosRol.Vendedor, "ok")]) with
        { EsSimulacion = false };

        insumos.Rubro("fines").Motivo.Should().Be("comparendos_consulta_fallida");
    }
}
