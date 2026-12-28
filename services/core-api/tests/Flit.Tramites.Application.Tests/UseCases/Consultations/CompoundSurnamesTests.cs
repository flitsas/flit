using Flit.Tramites.Application.UseCases.Consultations;
using FluentAssertions;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.Consultations;

/// <summary>Bug #15211 — apellidos desglosados recortados frente al nombre completo. Nombres ficticios.</summary>
public sealed class CompoundSurnamesTests
{
    private static string? Field(ConsultationResult result, string key) =>
        result.HydratedFields.FirstOrDefault(f => f.FieldKey == key)?.ValueText;

    [Theory]
    // Sobra un apellido con partícula: lo ya resuelto es el primer apellido compuesto.
    [InlineData("ANA MARIA GOMEZ RESTREPO DE LA CRUZ", "GOMEZ", "RESTREPO", "GOMEZ RESTREPO", "DE LA CRUZ")]
    // Solo había un apellido resuelto.
    [InlineData("ANA MARIA GOMEZ DE LA CRUZ", "GOMEZ", "", "GOMEZ", "DE LA CRUZ")]
    // El recorte cayó en medio de la partícula.
    [InlineData("ANA MARIA GOMEZ DE LA CRUZ", "GOMEZ", "DE", "GOMEZ", "DE LA CRUZ")]
    // Ambiguo (sin partícula): no se pierde ninguna palabra.
    [InlineData("ANA MARIA GOMEZ RESTREPO URIBE", "GOMEZ", "RESTREPO", "GOMEZ", "RESTREPO URIBE")]
    // Coincidencia ignorando tildes.
    [InlineData("ANA MARIA GÓMEZ RESTREPO DE LA CRUZ", "GOMEZ", "RESTREPO", "GÓMEZ RESTREPO", "DE LA CRUZ")]
    public void CompleteSurnames_NombreCompletoMasLargo_CompletaLosApellidos(
        string full, string first, string second, string expectedFirst, string expectedSecond)
    {
        var names = DriverNameResolver.FromParts("ANA", "MARIA", first, second);

        var result = DriverNameResolver.CompleteSurnames(names, full);

        result.FirstLastName.Should().Be(expectedFirst);
        result.SecondLastName.Should().Be(expectedSecond);
    }

    [Theory]
    [InlineData("ANA MARIA GOMEZ RESTREPO")]           // ya coincide
    [InlineData("GOMEZ RESTREPO DE LA CRUZ ANA MARIA")] // apellidos primero
    [InlineData("ANA MARIA URIBE RESTREPO DE LA CRUZ")] // otros apellidos
    [InlineData("A** M**** G**** R******* DE LA C***")]  // enmascarado
    [InlineData(null)]
    public void CompleteSurnames_SinCoincidencia_NoCambiaNada(string? full)
    {
        var names = DriverNameResolver.FromParts("ANA", "MARIA", "GOMEZ", "RESTREPO");

        DriverNameResolver.CompleteSurnames(names, full).Should().Be(names);
    }

    [Fact]
    public void Verifik_ApellidosRecortados_SeCompletanDesdeElNombreCompleto()
    {
        var result = VerifikConductorResultMapper.Map(new VerifikConductorResponse
        {
            Data = new VerifikConductorData
            {
                FirstName = "ANA MARIA",
                LastName = "GOMEZ RESTREPO",
                FullName = "ANA MARIA GOMEZ RESTREPO DE LA CRUZ",
            },
        });

        Field(result, "person_first_last_name").Should().Be("GOMEZ RESTREPO");
        Field(result, "person_second_last_name").Should().Be("DE LA CRUZ");
        Field(result, "person_last_name").Should().Be("GOMEZ RESTREPO DE LA CRUZ");
    }

    [Fact]
    public void Verifik_ApellidosCompletosSinDesglose_PrimerApellidoCompuesto()
    {
        var names = DriverNameResolver.FromCombined("ANA", "GOMEZ RESTREPO DE LA CRUZ");

        names.FirstLastName.Should().Be("GOMEZ RESTREPO");
        names.SecondLastName.Should().Be("DE LA CRUZ");
    }

    [Theory]
    [InlineData("ANA MARIA GOMEZ RESTREPO DE LA CRUZ")]
    [InlineData("A** M**** G**** R******* DE LA C***")]
    public void Kyverum_ApellidosRecortados_SeCompletanSiElNombreCompletoEsLegible(string nombreIdentidad)
    {
        var result = KyverumRuntConductorResultMapper.Map(new KyverumRuntPersonaResponse
        {
            Identidad = new KyverumRuntIdentidad
            {
                PrimerNombre = "ANA",
                SegundoNombre = "MARIA",
                PrimerApellido = "GOMEZ",
                SegundoApellido = "RESTREPO",
                NombreCompleto = nombreIdentidad,
            },
            Persona = new KyverumRuntPersona { NombreCompleto = "ANA MARIA GOMEZ RESTREPO DE LA CRUZ" },
        });

        Field(result, "person_last_name").Should().Be("GOMEZ RESTREPO DE LA CRUZ");
        Field(result, "person_full_name").Should().Be("ANA MARIA GOMEZ RESTREPO DE LA CRUZ");
    }
}
