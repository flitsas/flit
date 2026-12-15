using System.Text.Json;
using FluentAssertions;
using Flit.Infrastructure.Messaging;
using Flit.Platform.Sdk.Messaging;
using Flit.Tramites.Domain.Repositories;
using Xunit;

namespace Flit.Infrastructure.Tests.Messaging;

/// <summary>HU #15006 (Épica #14676) — contrato del evento «lote terminado»: tipo, sobre y carga mínima sin datos personales.</summary>
public sealed class CargaDocumentosLoteTerminadoEventoTests
{
    [Fact]
    public void ElTipoEsDelProductorTramites_YLaCargaTrae_SoloIdentificadoresEstadoYContadores()
    {
        TramitesEventos.CargaDocumentosLoteTerminado.Should().Be("tramites.carga_documentos.lote_terminado")
            .And.StartWith(TramitesEventos.Productor + ".");
        var lote = Guid.NewGuid();
        var tenant = Guid.NewGuid();
        var dueno = Guid.NewGuid();

        var json = JsonSerializer.SerializeToElement(
            TramitesEventos.Datos(new LoteConfirmacionCerrado(lote, tenant, dueno, "completado_parcial", 3, 1, 2), dueno, "tramites"),
            EventEnvelope.JsonOptions);

        json.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(
            "loteId", "tenantId", "principalKey", "canal", "estado", "adjuntados", "noCargados", "fallidos", "omitidos");
        json.GetProperty("loteId").GetGuid().Should().Be(lote);
        json.GetProperty("tenantId").GetGuid().Should().Be(tenant);
        json.GetProperty("estado").GetString().Should().Be("completado_parcial");
        json.GetProperty("adjuntados").GetInt32().Should().Be(3);
        json.GetProperty("noCargados").GetInt32().Should().Be(3, "fallidos + omitidos");
    }
}
