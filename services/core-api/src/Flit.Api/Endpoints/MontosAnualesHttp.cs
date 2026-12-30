using System.Text.Json.Serialization;
using Flit.Admin.Application.Plataforma.MontosAnuales;

namespace Flit.Api.Endpoints;

/// <summary>Respuesta HTTP de los rechazos del servicio FLIT y de las tarifas SOAT: solo código y posición.</summary>
internal static class MontosAnualesHttp
{
    public static IResult Rechazar(MontosAnualesError error) =>
        Results.Json(
            new Cuerpo(error.Error, error.ItemIndex),
            statusCode: error.Tipo switch
            {
                MontosAnualesFallo.NoEncontrado => StatusCodes.Status404NotFound,
                MontosAnualesFallo.Conflicto => StatusCodes.Status409Conflict,
                _ => StatusCodes.Status422UnprocessableEntity,
            });

    private sealed record Cuerpo(
        string Error,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ItemIndex);
}
