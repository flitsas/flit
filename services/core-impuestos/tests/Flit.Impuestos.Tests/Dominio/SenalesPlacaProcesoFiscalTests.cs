using Flit.Impuestos.Domain.Liquidaciones;
using FluentAssertions;
using Xunit;

namespace Flit.Impuestos.Tests.Dominio;

/// <summary>
/// HU #14959 (contrato del webhook §4.2.1) — <see cref="SenalesPlaca"/>: una vigencia con procesos fiscales (origen
/// <c>fiscal_processes</c>) activa COACTIVO_O_EMBARGO con «Proceso fiscal o de cobro coactivo», liquidada o no; los orígenes
/// <c>period_not_liquidable</c> y <c>receipt_other_holder</c> se mantienen y una vigencia nunca lleva dos COACTIVO_O_EMBARGO.
/// </summary>
/// <example>
/// <code>
/// var s = SenalesPlaca.Evaluar([Ejecucion([new VigenciaParaSenales(2025, 1_000m, null, ConProcesoFiscal: true)])], Hoy, 15);
/// s[0].De(2025); // [SIN_FECHA_LIMITE, COACTIVO_O_EMBARGO «Proceso fiscal o de cobro coactivo»]
/// </code>
/// </example>
public sealed class SenalesPlacaProcesoFiscalTests
{
    private static readonly DateOnly Hoy = new(2026, 12, 10);
    private static readonly DateOnly Limite = new(2027, 3, 1);

    [Fact]
    public void Vigencia_liquidada_con_procesos_activa_coactivo_con_su_texto()
    {
        var s = SenalesPlaca.Evaluar([Ejecucion([new VigenciaParaSenales(2025, 1_014_000m, Limite, ConProcesoFiscal: true), new VigenciaParaSenales(2026, 884_000m, Limite)])], Hoy, 15);

        s[0].De(2025).Should().ContainSingle(x => x.Tipo == TipoSenalVigencia.CoactivoOEmbargo)
            .Which.Texto.Should().Be("Proceso fiscal o de cobro coactivo");
        s[0].De(2026).Should().NotContain(x => x.Tipo == TipoSenalVigencia.CoactivoOEmbargo);
        SenalesPlaca.OrigenProcesosFiscales.Should().Be("fiscal_processes");
    }

    [Fact]
    public void Los_origenes_existentes_se_mantienen_y_no_se_duplica_la_senal()
    {
        var avisos = new[] { new AvisoParaSenales("period_not_liquidable", 2024), new AvisoParaSenales("receipt_other_holder", 2023) };
        var s = SenalesPlaca.Evaluar([Ejecucion(
            [new VigenciaParaSenales(2024, null, Limite, ConProcesoFiscal: true), new VigenciaParaSenales(2023, 300_000m, Limite, ConProcesoFiscal: true),
             new VigenciaParaSenales(2022, null, Limite)],
            [.. avisos, new AvisoParaSenales("period_not_liquidable", 2022)])], Hoy, 15);

        s[0].De(2024).Where(x => x.Tipo == TipoSenalVigencia.CoactivoOEmbargo).Select(x => x.Texto)
            .Should().Equal("Deuda sin cuantificar — posible cobro coactivo, bloqueo o acuerdo de pago");
        s[0].De(2023).Where(x => x.Tipo == TipoSenalVigencia.CoactivoOEmbargo).Select(x => x.Texto)
            .Should().Equal("Cobro coactivo a nombre de un propietario anterior");
        s[0].De(2022).Where(x => x.Tipo == TipoSenalVigencia.CoactivoOEmbargo).Select(x => x.Texto)
            .Should().Equal(["Deuda sin cuantificar — posible cobro coactivo, bloqueo o acuerdo de pago"], "sin procesos sigue el origen del warning");
    }

    private static EjecucionParaSenales Ejecucion(VigenciaParaSenales[] vigencias, AvisoParaSenales[]? avisos = null) =>
        new(true, "con_deuda", 2026, vigencias, avisos ?? [], null);
}
