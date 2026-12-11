using System.Text.RegularExpressions;

namespace Flit.Iruc.Api.Catalogo;

/// <summary>
/// Campo de la respuesta del proveedor que IRUC muestra en el resultado. <see cref="CampoProveedor"/> es la ruta en el JSON
/// que devuelve el proveedor (p. ej. <c>vehiculo.placa</c>); <see cref="CampoIruc"/> es el nombre con el que se muestra.
/// </summary>
public sealed partial record CampoMapeo(string CampoProveedor, string CampoIruc)
{
    public const int MaximoCampos = 30;

    [GeneratedRegex("^[A-Za-z0-9_-]+(\\.[A-Za-z0-9_-]+)*$")]
    private static partial Regex RutaValida();

    /// <summary>Motivo por el que el mapeo no sirve, o <c>null</c>. Una lista vacía es válida: se muestra la respuesta completa.</summary>
    public static string? Validar(IReadOnlyList<CampoMapeo> mapeo)
    {
        ArgumentNullException.ThrowIfNull(mapeo);
        if (mapeo.Count > MaximoCampos)
            return $"Un servicio admite como máximo {MaximoCampos} campos de respuesta.";
        foreach (var c in mapeo)
        {
            var origen = (c.CampoProveedor ?? string.Empty).Trim();
            var destino = (c.CampoIruc ?? string.Empty).Trim();
            if (origen.Length == 0 || origen.Length > 200 || !RutaValida().IsMatch(origen))
                return "El campo que devuelve el proveedor solo puede tener letras, números, guion bajo, guion y puntos entre niveles (p. ej. vehiculo.placa).";
            if (destino.Length == 0 || destino.Length > 60)
                return "Indique el nombre con el que se muestra cada campo en IRUC (máximo 60 caracteres).";
        }
        if (mapeo.Select(c => c.CampoIruc.Trim().ToLowerInvariant()).Distinct().Count() != mapeo.Count)
            return "No repita el nombre con el que se muestra un campo en IRUC.";
        return null;
    }

    /// <summary>
    /// Aplica el mapeo a la respuesta del proveedor. Sin mapeo devuelve el cuerpo completo. Con mapeo devuelve un objeto JSON
    /// con los campos pedidos; si la respuesta no es JSON, devuelve <paramref name="motivo"/> y no hay resultado.
    /// </summary>
    public static string? Aplicar(IReadOnlyList<CampoMapeo> mapeo, string? cuerpo, out string? motivo)
    {
        ArgumentNullException.ThrowIfNull(mapeo);
        motivo = null;
        if (mapeo.Count == 0)
            return cuerpo;

        System.Text.Json.Nodes.JsonNode? raiz;
        try
        {
            raiz = System.Text.Json.Nodes.JsonNode.Parse(cuerpo ?? string.Empty);
        }
        catch (System.Text.Json.JsonException)
        {
            motivo = "La respuesta del proveedor no es JSON, así que no se pudo mostrar en IRUC.";
            return null;
        }

        var salida = new System.Text.Json.Nodes.JsonObject();
        foreach (var c in mapeo)
        {
            System.Text.Json.Nodes.JsonNode? actual = raiz;
            foreach (var parte in c.CampoProveedor.Trim().Split('.'))
                actual = actual is System.Text.Json.Nodes.JsonObject o && o.TryGetPropertyValue(parte, out var hijo) ? hijo : null;
            salida[c.CampoIruc.Trim()] = actual?.DeepClone();
        }
        return salida.ToJsonString();
    }
}
