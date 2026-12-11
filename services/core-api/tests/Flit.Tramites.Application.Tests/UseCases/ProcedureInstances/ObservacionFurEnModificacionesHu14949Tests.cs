using Flit.Tramites.Application.UseCases.ProcedureInstances.Estados;
using FluentAssertions;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>
/// HU #14949 — el evento <c>observacion_fur_actualizada</c> entra en la línea de Modificaciones (la línea de tiempo
/// que ven el gestor y el organismo) con la observación nueva y la anterior.
/// Uso de ejemplo: <c>StatusHistoryModificacionLectura.TryProject("observacion_fur_actualizada", id, at, user, payload, out var fila)</c>.
/// </summary>
public sealed class ObservacionFurEnModificacionesHu14949Tests
{
    private readonly DateTimeOffset _at = new(2026, 12, 10, 21, 49, 0, TimeSpan.Zero);

    [Fact]
    public void El_tipo_entra_en_la_lista_de_modificaciones()
    {
        StatusHistoryModificacionLectura.Tipos().Should().Contain("observacion_fur_actualizada");
    }

    [Fact]
    public void Proyecta_la_observacion_nueva_y_la_anterior_como_acto_de_control()
    {
        const string payload =
            """{"estado":"entregado","observacion":"Se entrega SOAT en físico","observacion_anterior":"Texto previo","actualizada_at":"2026-12-10T21:49:00Z"}""";

        var ok = StatusHistoryModificacionLectura.TryProject(
            "observacion_fur_actualizada", Guid.NewGuid(), _at, Guid.NewGuid(), payload, out var fila);

        ok.Should().BeTrue();
        fila.Etiqueta.Should().Be("Observación del FUR actualizada");
        fila.Nuevo.Should().Be("Se entrega SOAT en físico");
        fila.Anterior.Should().Be("Texto previo");
        fila.EsActoAdministrativo.Should().BeTrue();
    }

    [Fact]
    public void Sin_observacion_anterior_el_anterior_queda_vacio()
    {
        const string payload = """{"estado":"entregado","observacion":"Primera observación","observacion_anterior":null}""";

        StatusHistoryModificacionLectura.TryProject(
            "observacion_fur_actualizada", Guid.NewGuid(), _at, null, payload, out var fila).Should().BeTrue();

        fila.Nuevo.Should().Be("Primera observación");
        fila.Anterior.Should().BeEmpty();
    }
}
