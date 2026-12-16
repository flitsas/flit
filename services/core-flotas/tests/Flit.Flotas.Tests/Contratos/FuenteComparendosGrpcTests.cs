using Flit.Comparendos.Grpc.V1;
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
    public async Task Las_senales_cuentan_solo_los_pendientes_y_los_coactivos_por_placa()
    {
        var fuente = new ComparendosDePrueba();
        var hoy = new DateOnly(2026, 5, 1);
        fuente.Agregar("K-1", "ABC123", hoy, 100_000m, "Pendiente", "C02");
        fuente.Agregar("K-2", "ABC123", hoy, 200_000m, "Cobro coactivo pendiente", "C14");
        fuente.Agregar("K-3", "ABC123", hoy, 999_000m, "Pagado", "C02");
        fuente.Agregar("K-4", "DEF456", hoy, 50_000m, "Pendiente", "C02");

        var senales = await new SenalesDeComparendos(fuente).ParaPlacasAsync(["ABC123", "DEF456", "GHI789"], TestContext.Current.CancellationToken);

        senales["ABC123"].Pendientes.Should().Be(1, "K-2 no dice «Pendiente» exacto: sin dato de la fuente solo cuenta la situación Pendiente");
        senales["ABC123"].ValorPendiente.Should().Be(100_000m);
        senales["DEF456"].Pendientes.Should().Be(1);
        senales.ContainsKey("GHI789").Should().BeFalse();
    }
}
