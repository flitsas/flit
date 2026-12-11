using Flit.Identidad.Grpc.V1;
using Flit.Iruc.Api.Habilitaciones;
using FluentAssertions;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>La lista de compañías de IRUC sale de Identidad: solo se muestran empresas válidas, sin repetir y en orden.</summary>
public sealed class CompaniasPlataformaTests
{
    private static readonly Guid A = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid B = Guid.Parse("22222222-2222-4222-8222-222222222222");

    [Fact]
    public void DescartaIdsInvalidosYNombresVaciosYOrdenaPorNombre()
    {
        var empresas = new[]
        {
            new Empresa { Id = B.ToString(), Nombre = "  Zeta S.A.S  " },
            new Empresa { Id = "no-es-un-uuid", Nombre = "Fantasma" },
            new Empresa { Id = Guid.Empty.ToString(), Nombre = "Vacio" },
            new Empresa { Id = A.ToString(), Nombre = "Alfa S.A.S" },
            new Empresa { Id = A.ToString(), Nombre = "Alfa repetida" },
            new Empresa { Id = Guid.NewGuid().ToString(), Nombre = "   " },
        };

        var lista = CompaniasPlataformaIdentidad.Mapear(empresas);

        lista.Should().Equal(new CompaniaIruc(A, "Alfa S.A.S"), new CompaniaIruc(B, "Zeta S.A.S"));
    }

    [Fact]
    public void SinEmpresasDevuelveListaVacia()
    {
        CompaniasPlataformaIdentidad.Mapear(Array.Empty<Empresa>()).Should().BeEmpty();
    }
}
