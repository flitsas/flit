using System.Text.RegularExpressions;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>
/// Placa normalizada de una consulta (HU #15163, Feature #15162). La placa se trata como dato personal: vive en su columna para
/// poder filtrar sin descifrar el historial, pero NUNCA se escribe en logs.
/// </summary>
public static partial class PlacaConsulta
{
    public const int LongitudMaxima = 10;

    /// <summary>Mayúsculas y sin espacios ni guiones. <c>null</c> si el dato no tiene forma de placa (carro, moto o remolque).</summary>
    public static string? Normalizar(string? dato)
    {
        if (string.IsNullOrWhiteSpace(dato))
            return null;
        var limpio = new string(dato.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray()).ToUpperInvariant();
        return FormatoPlaca().IsMatch(limpio) ? limpio : null;
    }

    // Carro ABC123, moto ABC12D, moto sin letra final ABC12 + dígito/letra, remolque/maquinaria R12345 o S12345.
    [GeneratedRegex("^([A-Z]{3}[0-9]{2}[0-9A-Z]|[RS][0-9]{5})$", RegexOptions.CultureInvariant)]
    private static partial Regex FormatoPlaca();
}

/// <summary>
/// Consulta personalizada guardada por un usuario (filtros y columnas), única por (compañía, propietario, nombre). Los filtros y
/// las columnas son JSON de estructura propia de la pantalla; no llevan datos de consultas.
/// </summary>
public sealed class ConsultaGuardada
{
    private ConsultaGuardada() { }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    /// <summary>Identificador del usuario dueño de la consulta.</summary>
    public string Propietario { get; private set; } = string.Empty;
    public string Nombre { get; private set; } = string.Empty;
    public string Filtros { get; private set; } = "{}";
    public string Columnas { get; private set; } = "[]";
    public DateTimeOffset Creada { get; private set; }
    public DateTimeOffset? Actualizada { get; private set; }

    public static ConsultaGuardada Crear(Guid tenantId, string propietario, string nombre, string filtrosJson, string columnasJson, DateTimeOffset ahora)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("La compañía es obligatoria.", nameof(tenantId));
        if (string.IsNullOrWhiteSpace(propietario) || propietario.Trim().Length > 200)
            throw new ArgumentException("El propietario es obligatorio (máximo 200 caracteres).", nameof(propietario));
        var c = new ConsultaGuardada
        {
            Id = Guid.CreateVersion7(), TenantId = tenantId, Propietario = propietario.Trim(), Creada = ahora,
        };
        c.Aplicar(nombre, filtrosJson, columnasJson);
        return c;
    }

    public void Actualizar(string nombre, string filtrosJson, string columnasJson, DateTimeOffset ahora)
    {
        Aplicar(nombre, filtrosJson, columnasJson);
        Actualizada = ahora;
    }

    private void Aplicar(string nombre, string filtrosJson, string columnasJson)
    {
        if (string.IsNullOrWhiteSpace(nombre) || nombre.Trim().Length > 100)
            throw new ArgumentException("El nombre es obligatorio (máximo 100 caracteres).", nameof(nombre));
        if (string.IsNullOrWhiteSpace(filtrosJson) || string.IsNullOrWhiteSpace(columnasJson))
            throw new ArgumentException("Los filtros y las columnas son obligatorios (JSON).");
        Nombre = nombre.Trim();
        Filtros = filtrosJson;
        Columnas = columnasJson;
    }
}
