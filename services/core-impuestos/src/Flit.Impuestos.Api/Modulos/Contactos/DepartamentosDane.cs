using System.Collections.Frozen;

namespace Flit.Impuestos.Api.Modulos.Contactos;

/// <summary>
/// Catálogo DANE de los 33 departamentos de Colombia (32 y Bogotá D.C.), código de 2 dígitos → nombre. Lo usa el contacto de
/// liquidación (HU #14959) para validar el departamento de la dirección y para enviar <c>OwnerAddressDepartment</c> en mayúsculas
/// cuando el RUNT no lo trae.
/// </summary>
/// <example>
/// <code>
/// DepartamentosDane.Existe("25");          // true
/// DepartamentosDane.NombreMayusculas("25"); // "CUNDINAMARCA"
/// </code>
/// </example>
public static class DepartamentosDane
{
    public static readonly FrozenDictionary<string, string> Nombres = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["05"] = "Antioquia",
        ["08"] = "Atlántico",
        ["11"] = "Bogotá D.C.",
        ["13"] = "Bolívar",
        ["15"] = "Boyacá",
        ["17"] = "Caldas",
        ["18"] = "Caquetá",
        ["19"] = "Cauca",
        ["20"] = "Cesar",
        ["23"] = "Córdoba",
        ["25"] = "Cundinamarca",
        ["27"] = "Chocó",
        ["41"] = "Huila",
        ["44"] = "La Guajira",
        ["47"] = "Magdalena",
        ["50"] = "Meta",
        ["52"] = "Nariño",
        ["54"] = "Norte de Santander",
        ["63"] = "Quindío",
        ["66"] = "Risaralda",
        ["68"] = "Santander",
        ["70"] = "Sucre",
        ["73"] = "Tolima",
        ["76"] = "Valle del Cauca",
        ["81"] = "Arauca",
        ["85"] = "Casanare",
        ["86"] = "Putumayo",
        ["88"] = "Archipiélago de San Andrés, Providencia y Santa Catalina",
        ["91"] = "Amazonas",
        ["94"] = "Guainía",
        ["95"] = "Guaviare",
        ["97"] = "Vaupés",
        ["99"] = "Vichada",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public static bool Existe(string? codigo) => codigo is not null && Nombres.ContainsKey(codigo);

    /// <summary>
    /// Nombre del departamento en mayúsculas («CUNDINAMARCA», «BOGOTÁ D.C.»); null si el código no está en el catálogo. Invariante:
    /// el servicio corre en modo de globalización invariante (sin culturas como es-CO).
    /// </summary>
    public static string? NombreMayusculas(string? codigo) =>
        codigo is not null && Nombres.TryGetValue(codigo, out var nombre) ? nombre.ToUpperInvariant() : null;
}
