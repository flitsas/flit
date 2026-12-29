using System.Text.Json;
using System.Text.Json.Serialization;
using Flit.Comparendos.Domain.Dp.Cartas;

namespace Flit.Comparendos.Api.Modulos.TextosDp;

/// <summary>Cómo se guarda <see cref="ContenidoTextoDp"/> en <c>texto_dp_version.contenido</c>: la única puerta para leerlo y escribirlo.</summary>
public static class ContenidoTextoJson
{
    private static readonly JsonSerializerOptions Opciones = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public static string AJson(this ContenidoTextoDp contenido) => JsonSerializer.Serialize(contenido, Opciones);

    public static ContenidoTextoDp Leer(string json) => JsonSerializer.Deserialize<ContenidoTextoDp>(json, Opciones) is { } c
        ? new(c.Argumentos ?? [], c.Bloques ?? new Dictionary<string, string>())
        : ContenidoTextoDp.Vacio;
}
