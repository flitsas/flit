using Flit.Tramites.Application.UseCases.Cotizacion;
using Flit.Tramites.Domain.Tramites.Cotizacion;
using FluentAssertions;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.Cotizacion;

/// <summary>
/// HU #15306 — leer la cotización guardada. Uso de ejemplo:
/// <c>await handler.HandleAsync(tramiteId, tenantId, ct)</c>.
/// </summary>
public sealed class GetCotizacionTramiteHandlerTests
{
    private readonly CotizacionesEnMemoria _guardadas = new();

    private Task<(QuoteDto? Cotizacion, string? Error)> LeerAsync() =>
        new GetCotizacionTramiteHandler(_guardadas).HandleAsync(
            CotizacionDobles.Tramite, CotizacionDobles.Empresa, TestContext.Current.CancellationToken);

    [Fact]
    public async Task HU15306_AC2_NuncaCotizado_EsUnError_YTramiteInexistenteEsOtro()
    {
        (await LeerAsync()).Should().Be(((QuoteDto?)null, "cotizacion_no_encontrada"));
        _guardadas.EstadoDelTramite = null;
        (await LeerAsync()).Should().Be(((QuoteDto?)null, "tramite_no_encontrado"));
    }

    [Fact]
    public async Task HU15306_AC1_FueraDeBorrador_DevuelveLaGuardada()
    {
        var solicitud = CotizacionDobles.Traspaso();
        var insumos = await new CotizacionDobles().InsumosAsync(solicitud);
        _guardadas.Todas.Add(CotizacionSnapshot.Crear(solicitud, insumos, CotizadorCompaniaCalculator.Calcular(insumos), null));
        _guardadas.EstadoDelTramite = "aprobado";

        var (cotizacion, error) = await LeerAsync();

        error.Should().BeNull();
        cotizacion!.Id.Should().Be(_guardadas.Todas[0].Id);
        cotizacion.CanRequote.Should().BeFalse();
    }

    [Fact]
    public void HU15306_AC2_NoRecalcula_SoloDependeDeLoGuardado() =>
        typeof(GetCotizacionTramiteHandler).GetConstructors().Single().GetParameters().Should().ContainSingle();
}
