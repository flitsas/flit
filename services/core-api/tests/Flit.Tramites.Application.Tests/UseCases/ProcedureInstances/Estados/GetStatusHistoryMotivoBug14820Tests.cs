using Flit.Tramites.Application.UseCases.ProcedureInstances.Estados;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances.Estados;

// Bug #14820 — el motivo de un paso de estado (p. ej. anulación) debe viajar en Modificaciones,
// que es la lista que pinta la línea de tiempo del detalle. Antes se descartaba en la proyección.
public sealed class GetStatusHistoryMotivoBug14820Tests
{
    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly GetStatusHistoryHandler _handler;

    private static readonly Guid InstanceId = Guid.NewGuid();
    private static readonly Guid TenantId = Guid.NewGuid();

    public GetStatusHistoryMotivoBug14820Tests()
    {
        _handler = new GetStatusHistoryHandler(_repo);
    }

    [Fact]
    public async Task PasoAnuladoConMotivo_SaleEnModificacionesConMotivo()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = DateTimeOffset.UtcNow;
        var anulado = new ProcedureInstanceStatusHistoryEntry(
            Guid.NewGuid(), "preparado", "anulado", now, Guid.NewGuid(), "Ana Gestora", "Error en la placa");

        _repo.GetStatusHistoryPageAsync(InstanceId, TenantId, 0, 20, ct)
            .Returns(((IReadOnlyList<ProcedureInstanceStatusHistoryEntry>)[anulado], 1));
        _repo.GetModificacionesPageAsync(InstanceId, TenantId, 0, 20, ct)
            .Returns(((IReadOnlyList<ProcedureInstanceModificacionEntry>)[], 0));

        var (result, error) = await _handler.HandleAsync(InstanceId, TenantId, 1, 20, ct);

        error.Should().BeNull();
        var estado = result!.Modificaciones!.Should().ContainSingle(m => m.Campo == "estado").Subject;
        estado.Anterior.Should().Be("preparado");
        estado.Nuevo.Should().Be("anulado");
        estado.Motivo.Should().Be("Error en la placa");
    }

    [Fact]
    public async Task PasoDeEstado_LlevaCorreoDeQuienLoHizo()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = DateTimeOffset.UtcNow;
        var paso = new ProcedureInstanceStatusHistoryEntry(
            Guid.NewGuid(), "preparado", "anulado", now, Guid.NewGuid(), "Ana Gestora", "Motivo")
        {
            ChangedByEmail = "ana.gestora@empresa.local",
        };

        _repo.GetStatusHistoryPageAsync(InstanceId, TenantId, 0, 20, ct)
            .Returns(((IReadOnlyList<ProcedureInstanceStatusHistoryEntry>)[paso], 1));
        _repo.GetModificacionesPageAsync(InstanceId, TenantId, 0, 20, ct)
            .Returns(((IReadOnlyList<ProcedureInstanceModificacionEntry>)[], 0));

        var (result, _) = await _handler.HandleAsync(InstanceId, TenantId, 1, 20, ct);

        result!.Modificaciones!.Should().ContainSingle(m => m.Campo == "estado")
            .Which.ChangedByEmail.Should().Be("ana.gestora@empresa.local");
    }

    [Fact]
    public async Task PasoSinMotivo_DejaMotivoNulo()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = DateTimeOffset.UtcNow;
        var preparado = new ProcedureInstanceStatusHistoryEntry(
            Guid.NewGuid(), "borrador", "preparado", now, Guid.NewGuid(), "Ana Gestora", null);

        _repo.GetStatusHistoryPageAsync(InstanceId, TenantId, 0, 20, ct)
            .Returns(((IReadOnlyList<ProcedureInstanceStatusHistoryEntry>)[preparado], 1));
        _repo.GetModificacionesPageAsync(InstanceId, TenantId, 0, 20, ct)
            .Returns(((IReadOnlyList<ProcedureInstanceModificacionEntry>)[], 0));

        var (result, _) = await _handler.HandleAsync(InstanceId, TenantId, 1, 20, ct);

        result!.Modificaciones!.Should().ContainSingle(m => m.Campo == "estado")
            .Which.Motivo.Should().BeNull();
    }
}
