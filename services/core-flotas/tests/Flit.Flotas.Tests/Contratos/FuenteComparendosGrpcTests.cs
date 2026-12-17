using Flit.Comparendos.Grpc.V1;
using Flit.Flotas.Api.Modulos.Activos;
using Flit.Flotas.Api.Modulos.Contratos;
using Flit.Flotas.Tests.Apoyo;
using FluentAssertions;
using Xunit;

namespace Flit.Flotas.Tests.Contratos;

/// <summary>Lectura de la respuesta de core-comparendos (F5) y señales de comparendos del riesgo del activo.</summary>
public sealed class FuenteComparendosGrpcTests
{
    private static ComparendoPlaca Fila(string numero = "K-1", string placa = "ABC123", string fecha = "2026-03-10", string valor = "450000.00", string estado = "", bool pendiente = true) =>
        new() { Numero = numero, Placa = placa, FechaImposicion = fecha, Valor = valor, EstadoJuridico = estado, Pendiente = pendiente, CodigoInfraccion = " C14 ", DescripcionInfraccion = " Exceso de velocidad " };

    [Fact]
    public void Mapea_el_comparendo_con_su_fecha_valor_y_codigo()
    {
        var k = FuenteComparendosGrpc.Mapear(Fila(estado: "Cobro coactivo"))!;

        k.Numero.Should().Be("K-1");
        k.Fecha.Should().Be(new DateOnly(2026, 3, 10));
        k.Valor.Should().Be(450_000m);
        k.CodigoInfraccion.Should().Be("C14");
        k.Descripcion.Should().Be("Exceso de velocidad");
        k.EsPendiente.Should().BeTrue();
        k.EnCobroCoactivo.Should().BeTrue();
    }

    [Fact]
    public void Descarta_los_que_no_se_pueden_atribuir_y_tolera_valores_raros()
    {
        FuenteComparendosGrpc.Mapear(Fila(fecha: ""))!.Should().BeNull("sin fecha no se atribuye a un contrato ni a un conductor");
        FuenteComparendosGrpc.Mapear(Fila(placa: "")).Should().BeNull();
        FuenteComparendosGrpc.Mapear(Fila(valor: "no es número"))!.Valor.Should().Be(0m);
        FuenteComparendosGrpc.Mapear(Fila(valor: "-5"))!.Valor.Should().Be(0m);
        FuenteComparendosGrpc.Mapear(Fila(pendiente: false))!.Situacion.Should().Be("Cerrado");
        FuenteComparendosGrpc.Mapear(Fila(pendiente: false, estado: "Pagado"))!.EsPendiente.Should().BeFalse();
        FuenteComparendosGrpc.Mapear(Fila(pendiente: false, estado: "Cobro coactivo"))!.EnCobroCoactivo.Should().BeFalse("el coactivo ya pagado no cuenta");
    }

    [Fact]
    public async Task Las_senales_suman_comparendos_pendientes_coactivos_e_impuesto_por_placa()
    {
        var comparendos = new ComparendosDePrueba();
        var hoy = new DateOnly(2026, 5, 1);
        comparendos.Agregar("K-1", "ABC123", hoy, 100_000m, "Pendiente", "C02");
        comparendos.Agregar("K-2", "ABC123", hoy, 200_000m, "Cobro coactivo pendiente", "C14");
        comparendos.Agregar("K-3", "ABC123", hoy, 999_000m, "Pagado", "C02");
        comparendos.Agregar("K-4", "DEF456", hoy, 50_000m, "Pendiente", "C02");
        var impuestos = new ImpuestosDePrueba();
        impuestos.Poner(new ImpuestoDePlaca("ABC123", "CON_DEUDA", true, 884_000m));
        impuestos.Poner(new ImpuestoDePlaca("GHI789", "COACTIVO", true, null));
        impuestos.Poner(new ImpuestoDePlaca("JKL012", "AL_DIA", false, null));

        var senales = await new SenalesDePlataforma(comparendos, impuestos).ParaPlacasAsync(["ABC123", "DEF456", "GHI789", "JKL012", "MNO345"], TestContext.Current.CancellationToken);

        senales["ABC123"].Should().Be(new SenalesDePlaca(Pendientes: 1, ValorPendiente: 100_000m, EnCobroCoactivo: 0, ImpuestoMora: 1, ImpuestoCobro: 0),
            "K-2 no dice «Pendiente» exacto: sin dato de la fuente solo cuenta la situación Pendiente");
        senales["DEF456"].Should().Be(new SenalesDePlaca(Pendientes: 1, ValorPendiente: 50_000m));
        senales["GHI789"].Should().Be(new SenalesDePlaca(ImpuestoMora: 1, ImpuestoCobro: 1), "el coactivo con deuda cuenta en mora y en cobro");
        senales.ContainsKey("JKL012").Should().BeFalse("al día no aporta señales");
        senales.ContainsKey("MNO345").Should().BeFalse();
    }

    [Fact]
    public void Mapea_la_situacion_del_impuesto()
    {
        var s = FuenteImpuestosGrpc.Mapear(new Flit.Impuestos.Grpc.V1.SituacionImpuestoPlaca { Placa = "ABC123", Situacion = "COACTIVO", ConDeuda = true, TotalAPagar = "884000.00" });

        (s.Placa, s.ConDeuda, s.EnCobro, s.TotalAPagar).Should().Be(("ABC123", true, true, 884_000m));
        FuenteImpuestosGrpc.Mapear(new Flit.Impuestos.Grpc.V1.SituacionImpuestoPlaca { Placa = "A", Situacion = "CON_DEUDA", ConDeuda = true }).TotalAPagar.Should().BeNull("sin valor del portal");
    }
}
