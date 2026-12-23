using Flit.Tramites.Application.Identity;
using FluentAssertions;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>Bug #15224 — tras la aprobación solo se reintenta lo que puede arreglarse solo.</summary>
public sealed class Bug15224ReintentosTests
{
    [Theory]
    [InlineData(IdentityValidationCompletedConsumer.ErrorCertificadoPendiente, true)]
    [InlineData("storage_unavailable", true)]
    [InlineData("mandato_no_disponible", true)]
    [InlineData("organismo_requerido", false)]
    [InlineData("estado_invalido", false)]
    [InlineData("migrado_solo_lectura", false)]
    [InlineData("no_aplica", false)]
    [InlineData("not_found", false)]
    [InlineData("parte_invalida", false)]
    public void SoloLasFallasPasajerasSeReintentan(string error, bool reintenta) =>
        IdentityValidationCompletedConsumer.EsReintentable(error).Should().Be(reintenta);
}
