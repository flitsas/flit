using Flit.Tramites.Application.Identity;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>Bug #15224 — antes de iniciar una validación nueva, un enlace manual abierto de la persona la bloquea.</summary>
public sealed class Bug15224UnSoloEnlaceManualTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly Guid _tenant = Guid.NewGuid();

    public Bug15224UnSoloEnlaceManualTests() =>
        _repo.ListInFlightBlockersByDocumentAsync(_tenant, "CC", "100", Arg.Any<CancellationToken>())
            .Returns(Array.Empty<ProcedureInstanceBiometricValidation>());

    private Task<ProcedureInstanceBiometricValidation?> Liberar() =>
        IdentityInFlightRelease.LiberarAsync(_repo, null, _tenant, "CC", "100", DateTimeOffset.UtcNow, Ct);

    [Theory]
    [InlineData(BiometricEstados.ManualActivo)]
    [InlineData(BiometricEstados.PendienteRevisionManual)]
    [InlineData(BiometricEstados.Rechazado)]
    public async Task ConEnlaceManualAbierto_NoSeIniciaOtraValidacion(string estado)
    {
        var manual = new ProcedureInstanceBiometricValidation
        {
            Id = Guid.NewGuid(), TenantId = _tenant, Provider = BiometricProviders.Manual, Status = estado,
        };
        _repo.FindFlujoManualAbiertoAsync(_tenant, "CC", "100", null, null, Arg.Any<CancellationToken>()).Returns(manual);

        var bloqueo = await Liberar();

        bloqueo.Should().BeSameAs(manual);
        IdentityInFlightRelease.Conflicto(bloqueo!).Status.Should().Be(estado);
    }

    [Fact]
    public async Task SinEnlaceManualAbierto_ElDocumentoQuedaLibre() => (await Liberar()).Should().BeNull();
}
