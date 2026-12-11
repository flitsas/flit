using Flit.Impuestos.Api.Modulos.Libro;
using Flit.Impuestos.Api.Modulos.Resultados;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Domain.Liquidaciones;
using Flit.Impuestos.Tests.Resultados;
using FluentAssertions;
using Xunit;

namespace Flit.Impuestos.Tests.Libro;

/// <summary>
/// HU #14959 (contrato del webhook §4.2.1) — <see cref="ProyectorLibro.Observacion"/> lleva al libro mayor si cada vigencia trae
/// procesos fiscales (<see cref="VigenciaObservada.ConProcesoFiscal"/> = <c>fiscalProcesses</c> no vacío).
/// </summary>
/// <example>
/// <code>
/// var obs = ProyectorLibro.Observacion(item, intento, LectorResultado.DesdeConsulta(json)!, ahora)!;
/// obs.Vigencias.Single(v => v.Vigencia == 2025).ConProcesoFiscal; // true
/// </code>
/// </example>
public sealed class ProyectorLibroProcesoFiscalTests
{
    [Fact]
    public void La_observacion_marca_las_vigencias_con_procesos_fiscales()
    {
        var json = LectorResultadoProcesosFiscalesTests.Consulta("""[{"code":"13","description":"Ejecutoria de la Liquidación de Aforo"}]""");
        var r = LectorResultado.DesdeConsulta(json)!;
        var item = new LiquidacionItem { TenantId = Guid.NewGuid(), LiquidacionId = Guid.NewGuid(), Placa = "ABC123", PlacaCompaniaId = Guid.NewGuid() };
        var intento = LiquidacionItemIntento.Abrir(item, Disparo.Express, DateTimeOffset.UtcNow, "Operador Prueba");

        var obs = ProyectorLibro.Observacion(item, intento, r, DateTimeOffset.UtcNow)!;

        obs.Vigencias.Single(v => v.Vigencia == 2025).ConProcesoFiscal.Should().BeTrue();
        obs.Vigencias.Single(v => v.Vigencia == 2026).ConProcesoFiscal.Should().BeFalse("fiscalProcesses: []");
    }
}
