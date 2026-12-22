using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Flit.Iruc.Api.Catalogo;

/// <summary>
/// Enmascara la respuesta del proveedor antes de devolverla o guardarla (HU #15197). Enmascara por defecto: conserva la forma,
/// el tipo y los nombres de campo, y reemplaza TODO valor (texto, número y booleano) por uno fijo que no depende del original.
/// Los arreglos se reducen a su primer elemento, para no revelar cuántos registros tiene una persona. Un nombre de campo que
/// parece un dato (correo, espacios, tres dígitos seguidos) también se reemplaza.
/// </summary>
public static partial class EnmascaradorContrato
{
    private const int ProfundidadMaxima = 12;
    private const int CamposMaximos = 100;

    [GeneratedRegex(@"^(?!.*\d{3})[\p{L}_][\p{L}\p{N}_-]{0,59}$")]
    private static partial Regex NombreDeCampo();

    /// <summary>
    /// <paramref name="nombresConfiables"/>: nombres del primer nivel que escribió el administrador en el mapeo (no vienen del
    /// proveedor) y por eso se conservan tal cual.
    /// </summary>
    public static JsonNode? Enmascarar(JsonElement valor, IReadOnlyCollection<string>? nombresConfiables = null) =>
        Nodo(valor, nombresConfiables, 0);

    private const int CamposElegiblesMaximos = 500;

    /// <summary>
    /// Campos que se pueden elegir en el mapeo, en el orden de la respuesta. Solo nombres y tipos, nunca valores. Se entra en
    /// objetos, no en listas (una lista es un solo campo). Un nombre que parece un dato no se ofrece, ni lo que cuelga de él:
    /// reemplazado por <c>campo_N</c> no existiría en la respuesta real.
    /// </summary>
    public static IReadOnlyList<CampoRespuesta> Campos(JsonElement valor)
    {
        var campos = new List<CampoRespuesta>();
        Recorrer(valor, string.Empty, 0, campos);
        return campos.DistinctBy(c => c.Ruta).ToList();
    }

    private static void Recorrer(JsonElement valor, string prefijo, int nivel, List<CampoRespuesta> campos)
    {
        if (valor.ValueKind != JsonValueKind.Object || nivel >= ProfundidadMaxima - 1)
            return;
        foreach (var p in valor.EnumerateObject().Take(CamposMaximos))
        {
            var ruta = prefijo + p.Name;
            if (campos.Count >= CamposElegiblesMaximos)
                return;
            if (!NombreDeCampo().IsMatch(p.Name) || CampoMapeo.Validar([new CampoMapeo(ruta, "campo")]) is not null)
                continue;
            campos.Add(new CampoRespuesta(ruta, p.Value.ValueKind switch
            {
                JsonValueKind.String => "texto",
                JsonValueKind.Number => "numero",
                JsonValueKind.True or JsonValueKind.False => "sino",
                JsonValueKind.Array => "lista",
                JsonValueKind.Object => "objeto",
                _ => "nulo",
            }));
            Recorrer(p.Value, ruta + ".", nivel + 1, campos);
        }
    }

    private static JsonNode? Nodo(JsonElement valor, IReadOnlyCollection<string>? confiables, int nivel)
    {
        if (nivel >= ProfundidadMaxima)
            return JsonValue.Create(GeneradorContrato.TextoEjemplo);

        switch (valor.ValueKind)
        {
            case JsonValueKind.Object:
                var objeto = new JsonObject();
                var anonimos = 0;
                foreach (var p in valor.EnumerateObject().Take(CamposMaximos))
                {
                    var nombre = confiables?.Contains(p.Name) == true || NombreDeCampo().IsMatch(p.Name) ? p.Name : $"campo_{++anonimos}";
                    objeto[nombre] = Nodo(p.Value, null, nivel + 1);
                }
                return objeto;
            case JsonValueKind.Array:
                var arreglo = new JsonArray();
                if (valor.GetArrayLength() > 0)
                    arreglo.Add(Nodo(valor[0], null, nivel + 1));
                return arreglo;
            case JsonValueKind.String:
                return JsonValue.Create(GeneradorContrato.TextoEjemplo);
            case JsonValueKind.Number:
                return JsonValue.Create(0);
            case JsonValueKind.True:
            case JsonValueKind.False:
                return JsonValue.Create(false);
            default:
                return null;
        }
    }
}
