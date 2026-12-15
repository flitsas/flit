using System.Text.Json.Serialization;
using Flit.Diagnostico.Api.Modulos.Diagnosticos;
using Flit.Diagnostico.Api.Modulos.Vehiculos;

namespace Flit.Diagnostico.Api.Modulos.Carga;

/// <summary>Cuerpo de <c>POST /carga/previsualizar/validar-filas</c> (HU #14872 H-07a).</summary>
public sealed class PrevisualizarValidarFilasDto
{
    [JsonPropertyName("cabecera")]
    public CabeceraEntradaDto? Cabecera { get; init; }

    [JsonPropertyName("filas")]
    public IReadOnlyList<FilaCapturadaDto>? Filas { get; init; }
}