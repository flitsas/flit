using Flit.Admin.Domain.Companies.TransitOffices;
using FluentAssertions;
using Xunit;

namespace Flit.Admin.Tests.OtClientProcedures;

/// <summary>HU #14962 AC8 (fail-closed): el modo nuevo existe solo en base de datos; ninguna API puede escribirlo hasta A4.</summary>
public sealed class OtClientScopeModesA1Tests
{
    [Fact]
    public void ExceptoReservados_NoEsValidoParaEscrituraPorApi_Todavia()
    {
        OtClientScopeModes.ExceptoReservados.Should().Be("excepto_reservados");
        OtClientScopeModes.IsValid(OtClientScopeModes.ExceptoReservados).Should().BeFalse();
        OtClientScopeModes.IsValid(OtClientScopeModes.Todos).Should().BeTrue();
        OtClientScopeModes.IsValid(OtClientScopeModes.Especificos).Should().BeTrue();
    }
}
