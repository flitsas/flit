using Flit.Impuestos.Api.Modulos.Libro;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Domain.Libro;
using FluentAssertions;
using Xunit;

namespace Flit.Impuestos.Tests.Libro;

/// <summary>
/// HU #14959 (E2) — <see cref="ConciliadorObligaciones"/> en tabla, con las reglas de D.3, D1, D18 y CONTRATO §9.2: la vigencia vieja
/// que desaparece con deuda nueva se paga (inferido), paz y salvo cierra, sin_obligacion nunca es pagada, failed no cambia nada,
/// la no liquidable no suma como cero, otherCharges ya va en el total, prescripción probable, pago del portal y reaparición.
/// </summary>
/// <example>
/// <code>
/// var nuevas = ConciliadorObligaciones.Conciliar(obligaciones, Obs(t, "con_deuda", V(2026, 884_000m)));
/// </code>
/// </example>
public sealed class ConciliadorObligacionesTests
{
    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly Guid Placa = Guid.NewGuid();
    private static readonly DateTimeOffset Marzo = new(2026, 3, 10, 15, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Junio = new(2026, 6, 10, 15, 0, 0, TimeSpan.Zero);

    private static VigenciaObservada V(
        int vigencia, decimal? total, decimal? descuento = 10_000m, bool noLiquidable = false, decimal? sancion = 0m, decimal? intereses = 0m,
        bool conProceso = false) =>
        new(vigencia, 40_000_000m, total, sancion, intereses, descuento, total, new DateOnly(vigencia, 12, 20), noLiquidable, conProceso);

    private static ObservacionLibro Obs(
        DateTimeOffset t, string resultado, IReadOnlyList<VigenciaObservada> vigencias, string consulta = "succeeded", string? motivo = null,
        string departamento = "05", UltimoPagoObservado? pago = null) =>
        new(Tenant, Placa, Guid.NewGuid(), 1, t, consulta, resultado, motivo, departamento, vigencias, pago);

    private static List<ObligacionFiscal> Libro(params ObservacionLibro[] observaciones)
    {
        var libro = new List<ObligacionFiscal>();
        foreach (var o in observaciones)
            ConciliadorObligaciones.Conciliar(libro, o);
        return libro;
    }

    [Fact]
    public void E2_la_vigencia_vieja_desaparece_aunque_haya_deuda_nueva()
    {
        var libro = Libro(Obs(Marzo, "con_deuda", [V(2025, 800_000m)]), Obs(Junio, "con_deuda", [V(2026, 884_000m)]));

        var v2025 = libro.Single(o => o.Vigencia == 2025);
        v2025.Estado.Should().Be(EstadosObligacion.Pagada);
        v2025.CierreRegla.Should().Be(ReglasCierre.DesapareceConDeuda);
        v2025.ValorPagado.Should().Be(800_000m);
        v2025.PagoFuente.Should().Be(FuentesPago.Inferido);
        v2025.UltimaObservacionDeuda.Should().Be(Marzo, "t0 del intervalo");
        v2025.CierreDetectadoEn.Should().Be(Junio, "t1 del intervalo");
        v2025.FechaPago.Should().Be(new DateOnly(2026, 6, 10));
        libro.Single(o => o.Vigencia == 2026).Estado.Should().Be(EstadosObligacion.Abierta);
    }

    [Fact]
    public void E2_paz_y_salvo_cierra_y_conserva_el_total_inicial()
    {
        var libro = Libro(Obs(Marzo, "con_deuda", [V(2026, 900_000m)]), Obs(Marzo.AddDays(30), "con_deuda", [V(2026, 950_000m)]), Obs(Junio, "paz_y_salvo", []));

        var o = libro.Single();
        o.Estado.Should().Be(EstadosObligacion.Pagada);
        o.CierreRegla.Should().Be(ReglasCierre.PazYSalvo);
        o.TotalInicial.Should().Be(900_000m);
        o.TotalUltimo.Should().Be(950_000m);
        o.ValorPagado.Should().Be(950_000m);
    }

    [Fact]
    public void E2_sin_obligacion_no_es_paz_y_salvo()
    {
        var libro = Libro(Obs(Marzo, "con_deuda", [V(2026, 900_000m)]), Obs(Junio, "sin_obligacion", [], motivo: "cancelado_o_trasladado"));

        var o = libro.Single();
        o.Estado.Should().Be(EstadosObligacion.SinObligacion);
        o.CierreRegla.Should().Be(ReglasCierre.SinObligacion);
        o.ValorPagado.Should().BeNull();
        o.PagoFuente.Should().BeNull();
        o.EstadoMotivo.Should().Be("cancelado_o_trasladado");
    }

    [Fact]
    public void E2_failed_no_cambia_nada()
    {
        var libro = Libro(Obs(Marzo, "con_deuda", [V(2026, 900_000m)]));
        var antes = libro.Single().ActualizadoEn;

        ConciliadorObligaciones.Conciliar(libro, Obs(Junio, "error", [], consulta: "failed")).Should().BeEmpty();
        ConciliadorObligaciones.Conciliar(libro, Obs(Junio, "paz_y_salvo", [], consulta: "failed")).Should().BeEmpty();

        libro.Single().Estado.Should().Be(EstadosObligacion.Abierta);
        libro.Single().ActualizadoEn.Should().Be(antes);
    }

    [Fact]
    public void E2_vigencia_no_liquidable_queda_aparte_con_montos_null()
    {
        var libro = Libro(Obs(Marzo, "con_deuda", [V(2024, null, descuento: null, noLiquidable: true, sancion: null, intereses: null), V(2026, 884_000m)]));

        var o = libro.Single(x => x.Vigencia == 2024);
        o.Estado.Should().Be(EstadosObligacion.NoLiquidable);
        o.TotalInicial.Should().BeNull();
        o.TotalUltimo.Should().BeNull();
        CalculadoraLibro.DeudaLiquidable(libro).Should().Be(884_000m, "la no liquidable no suma como 0 ni como monto");
        CalculadoraLibro.DeudaSinCuantificar(libro).Should().Be(1);
    }

    [Fact]
    public void E2_otros_cargos_ya_van_en_el_total()
    {
        var libro = Libro(Obs(Marzo, "con_deuda", [V(2025, 1_014_000m)]));

        libro.Single().TotalInicial.Should().Be(1_014_000m);
    }

    [Fact]
    public void E2_prescripcion_probable_y_pago_posterior()
    {
        var libro = Libro(Obs(Marzo.AddYears(-1), "con_deuda", [V(2019, 300_000m), V(2025, 800_000m)]), Obs(Junio, "con_deuda", [V(2025, 820_000m)]));

        var v2019 = libro.Single(o => o.Vigencia == 2019);
        v2019.Estado.Should().Be(EstadosObligacion.Indeterminada);
        v2019.CierreRegla.Should().Be(ReglasCierre.PrescripcionProbable);
        v2019.ValorPagado.Should().BeNull();

        ConciliadorObligaciones.Conciliar(libro, Obs(Junio.AddDays(10), "con_deuda", [V(2025, 820_000m)], pago: new(2019, new DateOnly(2026, 6, 15), 310_000m)));

        v2019.Estado.Should().Be(EstadosObligacion.Pagada);
        v2019.CierreRegla.Should().Be(ReglasCierre.PagoPortal);
        v2019.PagoFuente.Should().Be(FuentesPago.Portal);
        v2019.ValorPagado.Should().Be(310_000m);
    }

    [Fact]
    public void E2_traslado_de_departamento_queda_indeterminada()
    {
        var libro = Libro(Obs(Marzo, "con_deuda", [V(2025, 800_000m)], departamento: "05"), Obs(Junio, "con_deuda", [V(2026, 884_000m)], departamento: "11"));

        var v2025 = libro.Single(o => o.Vigencia == 2025);
        v2025.Estado.Should().Be(EstadosObligacion.Indeterminada);
        v2025.CierreRegla.Should().Be(ReglasCierre.Traslado);
    }

    [Fact]
    public void E2_pago_informado_por_el_portal()
    {
        var libro = Libro(
            Obs(Marzo, "con_deuda", [V(2026, 5_700_000m)]),
            Obs(Junio, "paz_y_salvo", [], pago: new(2026, new DateOnly(2026, 4, 22), 5_610_000m)));

        var o = libro.Single();
        o.Estado.Should().Be(EstadosObligacion.Pagada);
        o.ValorPagado.Should().Be(5_610_000m);
        o.FechaPago.Should().Be(new DateOnly(2026, 4, 22));
        o.PagoFuente.Should().Be(FuentesPago.Portal);
    }

    [Fact]
    public void E2_reaparicion_reabre_con_rastro()
    {
        var libro = Libro(Obs(Marzo, "con_deuda", [V(2025, 800_000m)]), Obs(Junio, "paz_y_salvo", []), Obs(Junio.AddDays(5), "con_deuda", [V(2025, 805_000m)]));

        var o = libro.Single();
        o.Estado.Should().Be(EstadosObligacion.Abierta);
        o.ReabiertaVeces.Should().Be(1);
        o.ReabiertaEn.Should().Be(Junio.AddDays(5));
        o.CierreRegla.Should().BeNull();
        o.ValorPagado.Should().BeNull();
        o.TotalInicial.Should().Be(800_000m, "la foto inicial se conserva");
    }

    [Fact]
    public void E2_monto_null_se_guarda_null_y_no_suma()
    {
        var libro = Libro(Obs(Marzo, "con_deuda", [V(2026, null, descuento: null)]), Obs(Junio, "paz_y_salvo", []));

        var o = libro.Single();
        o.Estado.Should().Be(EstadosObligacion.Pagada);
        o.ValorPagado.Should().BeNull("sin dato, nunca 0");
        o.PagoFuente.Should().Be(FuentesPago.Inferido);
    }
    [Fact]
    public void C1_G1_impuesto_pleno_es_el_tax_de_la_ultima_observacion_con_dato()
    {
        var primera = new VigenciaObservada(2026, 40_000_000m, 3_200_000m, 0m, 0m, 320_000m, 2_880_000m, new DateOnly(2026, 12, 20), false);
        var segunda = new VigenciaObservada(2026, 40_000_000m, 3_250_000m, 0m, 0m, null, 3_250_000m, new DateOnly(2026, 12, 20), false);
        var sinTax = segunda with { Impuesto = null };

        var o = Libro(Obs(Marzo, "con_deuda", [primera]), Obs(Junio, "con_deuda", [segunda]), Obs(Junio.AddDays(1), "con_deuda", [sinTax])).Single();

        o.ImpuestoPleno.Should().Be(3_250_000m, "una observación sin tax no borra el último dato");
        o.TotalInicial.Should().Be(2_880_000m);
        o.ImpuestoInicial.Should().Be(3_200_000m);
    }

    [Fact]
    public void C10_reabrir_conserva_el_pago_manual()
    {
        var libro = Libro(Obs(Marzo, "con_deuda", [V(2025, 800_000m)]), Obs(Junio, "paz_y_salvo", []));
        var o = libro.Single();
        o.ValorPagado = 790_000m;
        o.PagoFuente = FuentesPago.Manual;
        o.FechaPago = new DateOnly(2026, 6, 1);

        ConciliadorObligaciones.Conciliar(libro, Obs(Junio.AddDays(5), "con_deuda", [V(2025, 805_000m)]));

        o.Estado.Should().Be(EstadosObligacion.Abierta);
        o.ValorPagado.Should().Be(790_000m);
        o.PagoFuente.Should().Be(FuentesPago.Manual);
        o.FechaPago.Should().Be(new DateOnly(2026, 6, 1));
    }

    [Fact]
    public void C21_anio_de_prescripcion_se_calcula_en_America_Bogota()
    {
        // 2027-01-01 03:00 UTC = 2026-12-31 22:00 en Bogotá: la vigencia 2021 aún no pasa de 5 años.
        var borde = new DateTimeOffset(2027, 1, 1, 3, 0, 0, TimeSpan.Zero);

        var o = Libro(Obs(Marzo, "con_deuda", [V(2021, 500_000m), V(2026, 900_000m)]), Obs(borde, "con_deuda", [V(2026, 900_000m)]))
            .Single(x => x.Vigencia == 2021);

        o.Estado.Should().Be(EstadosObligacion.Pagada);
        o.CierreRegla.Should().Be(ReglasCierre.DesapareceConDeuda);
    }

    // ------------------------------------------------------------------ procesos fiscales (contrato del webhook §4.2.1)

    [Fact]
    public void Proceso_fiscal_la_marca_se_enciende_y_se_apaga_con_la_ultima_observacion()
    {
        var libro = Libro(Obs(Marzo, "con_deuda", [V(2025, 800_000m, conProceso: true), V(2026, 884_000m)]));
        var v2025 = libro.Single(o => o.Vigencia == 2025);

        v2025.ConProcesoFiscal.Should().BeTrue("la vigencia nueva trae procesos fiscales");
        v2025.Estado.Should().Be(EstadosObligacion.Abierta, "liquidada con procesos sigue ABIERTA con sus montos");
        libro.Single(o => o.Vigencia == 2026).ConProcesoFiscal.Should().BeFalse();

        ConciliadorObligaciones.Conciliar(libro, Obs(Junio, "con_deuda", [V(2025, 805_000m), V(2026, 884_000m, conProceso: true)]));

        v2025.ConProcesoFiscal.Should().BeFalse("la última observación ya no trae procesos");
        libro.Single(o => o.Vigencia == 2026).ConProcesoFiscal.Should().BeTrue("la última observación los trae");
    }

    [Fact]
    public void Proceso_fiscal_en_vigencia_no_liquidable_y_una_no_liquidable_sin_procesos_no_lo_marca()
    {
        var libro = Libro(Obs(Marzo, "con_deuda", [
            V(2023, null, descuento: null, noLiquidable: true, sancion: null, intereses: null, conProceso: true),
            V(2024, null, descuento: null, noLiquidable: true, sancion: null, intereses: null)]));

        var con = libro.Single(o => o.Vigencia == 2023);
        con.Estado.Should().Be(EstadosObligacion.NoLiquidable);
        con.ConProcesoFiscal.Should().BeTrue();
        con.TotalUltimo.Should().BeNull("sin totalToPay el saldo es por confirmar, nunca 0");
        libro.Single(o => o.Vigencia == 2024).ConProcesoFiscal.Should().BeFalse("NO_LIQUIDABLE no implica proceso fiscal");
    }

    [Fact]
    public void Proceso_fiscal_una_ejecucion_failed_no_toca_la_marca()
    {
        var libro = Libro(Obs(Marzo, "con_deuda", [V(2025, 800_000m, conProceso: true)]));

        ConciliadorObligaciones.Conciliar(libro, Obs(Junio, "error", [V(2025, 800_000m)], consulta: "failed"));

        libro.Single().ConProcesoFiscal.Should().BeTrue();
    }
}
