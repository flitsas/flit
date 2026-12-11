namespace Flit.Iruc.Api.Catalogo;

/// <summary>
/// Parámetro que IRUC envía a la API externa del servicio. <see cref="Nombre"/> es el que espera el proveedor (p. ej. <c>placa</c>).
/// <see cref="Origen"/> <c>usuario</c>: el valor es el dato que escribe quien consulta. <c>fijo</c>: el valor es <see cref="ValorFijo"/>.
/// <see cref="Ubicacion"/> <c>url</c> (?nombre=valor) o <c>cuerpo</c> (campo JSON).
/// </summary>
public sealed record ParametroServicio(string Nombre, string Origen, string Etiqueta, string ValorFijo, string Ubicacion)
{
    public const string OrigenUsuario = "usuario";
    public const string OrigenFijo = "fijo";
    public const string UbicacionUrl = "url";
    public const string UbicacionCuerpo = "cuerpo";

    /// <summary>Motivo por el que la lista no sirve, o <c>null</c> si es válida. Un parámetro no repite nombre y tiene su dato.</summary>
    public static string? Validar(IReadOnlyList<ParametroServicio> parametros)
    {
        ArgumentNullException.ThrowIfNull(parametros);
        if (parametros.Count == 0)
            return "Agregue al menos un parámetro que se envíe a la API.";
        if (parametros.Any(p => string.IsNullOrWhiteSpace(p.Nombre) || p.Nombre.Trim().Length > 60))
            return "Cada parámetro necesita el nombre que espera la API (máximo 60 caracteres).";
        if (parametros.Select(p => p.Nombre.Trim().ToLowerInvariant()).Distinct().Count() != parametros.Count)
            return "No repita el nombre de un parámetro.";
        foreach (var p in parametros)
        {
            if (p.Origen is not (OrigenUsuario or OrigenFijo))
                return "El origen del parámetro no es válido: use usuario o fijo.";
            if (p.Ubicacion is not (UbicacionUrl or UbicacionCuerpo))
                return "La ubicación del parámetro no es válida: use url o cuerpo.";
            if (p.Origen == OrigenUsuario && string.IsNullOrWhiteSpace(p.Etiqueta))
                return "Indique cómo lo llama el usuario para cada parámetro que él escribe.";
            if (p.Origen == OrigenFijo && string.IsNullOrWhiteSpace(p.ValorFijo))
                return "Indique el valor fijo de cada parámetro fijo.";
        }
        return null;
    }
}
