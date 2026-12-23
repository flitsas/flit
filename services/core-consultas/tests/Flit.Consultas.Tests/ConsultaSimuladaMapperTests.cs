using Flit.Consultas.Grpc.Mapping;
using Flit.Tramites.Application.UseCases.Consultations;
using FluentAssertions;
using Xunit;

namespace Flit.Consultas.Tests;

/// <summary>La marca de consulta simulada viaja por gRPC y no queda como campo del trámite.</summary>
public sealed class ConsultaSimuladaMapperTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LaMarcaDeSimulado_SobreviveElViajeSinAgregarCampos(bool simulado)
    {
        var original = new ConsultationResult("verifik_simit", "green", [], [new HydratedField("x", "1", null)])
        {
            Simulado = simulado,
        };

        var vuelta = ResultadoConsultaMapper.FromProto(ResultadoConsultaMapper.ToProto(original, incluirCruda: false));

        vuelta.Simulado.Should().Be(simulado);
        vuelta.HydratedFields.Should().ContainSingle().Which.FieldKey.Should().Be("x");
    }
}
