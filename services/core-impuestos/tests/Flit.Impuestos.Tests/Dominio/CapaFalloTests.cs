using Flit.Impuestos.Domain.Liquidaciones;
using FluentAssertions;
using Xunit;

namespace Flit.Impuestos.Tests.Dominio;

/// <summary>
/// HU #14959 (C3) — regla única de la capa del fallo: RUNT para datos incompletos del RUNT, placa no encontrada y RUNT transitorio
/// agotado; IMPUESTO para errores del scraper, rechazos del API e <c>DEPARTAMENTO_NO_HABILITADO</c>. El parcial es éxito con aviso
/// (capa null) y una ejecución en curso no tiene capa.
/// </summary>
/// <example>
/// <code>
/// CapasDeFallo.De(EstadoItem.DatosIncompletos, null); // CapaFallo.Runt
/// </code>
/// </example>
public sealed class CapaFalloTests
{
    [Theory]
    [InlineData(EstadoItem.DatosIncompletos, null, CapaFallo.Runt)]
    [InlineData(EstadoItem.Error, "RUNT_PLACA_NO_ENCONTRADA", CapaFallo.Runt)]
    [InlineData(EstadoItem.Error, "RUNT_NO_DISPONIBLE", CapaFallo.Runt)]
    [InlineData(EstadoItem.Error, "captcha_blocked", CapaFallo.Impuesto)]
    [InlineData(EstadoItem.Error, "department_unsupported", CapaFallo.Impuesto)]
    [InlineData(EstadoItem.Error, "CREDENCIAL_RECHAZADA", CapaFallo.Impuesto)]
    [InlineData(EstadoItem.Error, null, CapaFallo.Impuesto)]
    [InlineData(EstadoItem.DepartamentoNoHabilitado, null, CapaFallo.Impuesto)]
    [InlineData(EstadoItem.InciertoRequiereDecision, null, CapaFallo.Impuesto)]
    public void Fallos_por_capa(EstadoItem estado, string? codigo, CapaFallo capa)
    {
        CapasDeFallo.De(estado, codigo).Should().Be(capa);
    }

    [Theory]
    [InlineData(EstadoItem.Exitoso, "pdf_download_failed")]
    [InlineData(EstadoItem.Exitoso, null)]
    [InlineData(EstadoItem.NoAplica, "servicio_publico")]
    [InlineData(EstadoItem.Omitida, null)]
    [InlineData(EstadoItem.Enviado, null)]
    [InlineData(EstadoItem.Pendiente, null)]
    public void Exito_parcial_y_en_curso_no_tienen_capa(EstadoItem estado, string? codigo)
    {
        CapasDeFallo.De(estado, codigo).Should().BeNull();
    }
}
