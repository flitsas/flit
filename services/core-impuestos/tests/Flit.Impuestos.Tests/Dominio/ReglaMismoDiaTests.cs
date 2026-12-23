using Flit.Impuestos.Domain.Liquidaciones;
using FluentAssertions;
using Xunit;

namespace Flit.Impuestos.Tests.Dominio;

/// <summary>
/// HU #14959 (B4, D10.2) — tabla de la regla del mismo día: se omite solo si la última del día quedó en paz y salvo, sin
/// obligación o en curso; con deuda o en error se liquida; la manual nunca se omite.
/// </summary>
/// <example>
/// <code>
/// ReglaMismoDia.MotivoOmision(false, UltimaDelDia.EnCurso); // MensajeEnCurso
/// </code>
/// </example>
public sealed class ReglaMismoDiaTests
{
    [Theory]
    [InlineData(EstadoItem.ConsultandoRunt, null, UltimaDelDia.EnCurso)]
    [InlineData(EstadoItem.Enviado, null, UltimaDelDia.EnCurso)]
    [InlineData(EstadoItem.Incierto, null, UltimaDelDia.EnCurso)]
    [InlineData(EstadoItem.Exitoso, "paz_y_salvo", UltimaDelDia.PazYSalvo)]
    [InlineData(EstadoItem.Exitoso, "sin_obligacion", UltimaDelDia.SinObligacion)]
    [InlineData(EstadoItem.Exitoso, "con_deuda", UltimaDelDia.ConDeuda)]
    [InlineData(EstadoItem.Error, "error", UltimaDelDia.Fallida)]
    [InlineData(EstadoItem.DatosIncompletos, null, UltimaDelDia.Fallida)]
    public void Clasifica_la_ultima_del_dia(EstadoItem estado, string? resultado, UltimaDelDia esperada) =>
        ReglaMismoDia.Clasificar(estado, resultado).Should().Be(esperada);

    [Theory]
    [InlineData(UltimaDelDia.EnCurso, ReglaMismoDia.MensajeEnCurso)]
    [InlineData(UltimaDelDia.PazYSalvo, ReglaMismoDia.MensajePazYSalvo)]
    [InlineData(UltimaDelDia.SinObligacion, ReglaMismoDia.MensajeSinObligacion)]
    [InlineData(UltimaDelDia.ConDeuda, null)]
    [InlineData(UltimaDelDia.Fallida, null)]
    [InlineData(UltimaDelDia.Ninguna, null)]
    public void La_carga_automatica_omite_solo_en_curso_paz_y_salvo_o_sin_obligacion(UltimaDelDia ultima, string? motivo) =>
        ReglaMismoDia.MotivoOmision(manual: false, ultima).Should().Be(motivo);

    [Theory]
    [InlineData(UltimaDelDia.EnCurso)]
    [InlineData(UltimaDelDia.PazYSalvo)]
    [InlineData(UltimaDelDia.SinObligacion)]
    public void La_manual_nunca_se_omite(UltimaDelDia ultima) =>
        ReglaMismoDia.MotivoOmision(manual: true, ultima).Should().BeNull();
}
