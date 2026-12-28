using System.Text.Json;

namespace Flit.Tramites.Domain.Tramites.Services;

/// <summary>
/// Evidencia de que el documento de una persona se consultó realmente en el RUNT dentro de un
/// trámite. Se registra como evento de la instancia al resolverse la consulta con resultado
/// encontrado.
///
/// <para>Existe porque el wizard daba la consulta por hecha con solo tener el documento digitado:
/// bastaba escribir una cédula para que el gate del actor pasara. Con esta evidencia el gate puede
/// exigir la consulta de verdad en los actores cuyo tipo de trámite la marca con
/// <c>requiresRunt</c>.</para>
/// </summary>
public static class RuntPersonaConsultada
{
    public const string Tipo = "runt_persona_consultada";

    /// <summary>
    /// El RUNT respondió pero no tiene datos de la persona. No satisface el gate por sí sola: habilita la
    /// confirmación manual de ese documento en ese trámite.
    /// </summary>
    public const string TipoSinDatos = "runt_persona_sin_datos";

    /// <summary>
    /// El usuario confirmó bajo su responsabilidad los nombres de una persona sin datos en el RUNT. Cuenta
    /// como consulta para el gate de actores.
    /// </summary>
    public const string TipoConfirmadaManual = "runt_persona_confirmada_manual";

    /// <summary>Clave de comparación: tipo y número normalizados, sin espacios ni mayúsculas.</summary>
    public static string Key(string? documentType, string? documentNumber) =>
        $"{documentType?.Trim().ToUpperInvariant()}|{documentNumber?.Trim().ToUpperInvariant()}";

    public static string Payload(string documentType, string documentNumber) =>
        JsonSerializer.Serialize(new
        {
            documentType = documentType.Trim().ToUpperInvariant(),
            documentNumber = documentNumber.Trim(),
        });

    /// <summary>Payload de <see cref="TipoConfirmadaManual"/>: el documento más los nombres confirmados.</summary>
    public static string PayloadConfirmacion(string documentType, string documentNumber, string nombres, string apellidos) =>
        JsonSerializer.Serialize(new
        {
            documentType = documentType.Trim().ToUpperInvariant(),
            documentNumber = documentNumber.Trim(),
            nombres,
            apellidos,
        });

    /// <summary>
    /// Documentos cuya ÚLTIMA respuesta del RUNT fue «sin datos». Recibe los eventos
    /// <see cref="Tipo"/> y <see cref="TipoSinDatos"/> del trámite, del más reciente al más antiguo.
    /// </summary>
    public static IReadOnlySet<string> ClavesSinDatosVigentes(IEnumerable<(string Tipo, string? Payload)> recientesPrimero)
    {
        ArgumentNullException.ThrowIfNull(recientesPrimero);

        var vistos = new HashSet<string>(StringComparer.Ordinal);
        var sinDatos = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (tipo, payload) in recientesPrimero)
        {
            if (KeyFromPayload(payload) is { } key && vistos.Add(key) && tipo == TipoSinDatos)
                sinDatos.Add(key);
        }

        return sinDatos;
    }

    /// <summary>
    /// Lee la clave del payload de un evento. Devuelve <c>null</c> si el payload no tiene la forma
    /// esperada (evento de otra versión o corrupto): un dato ilegible no cuenta como evidencia.
    /// </summary>
    public static string? KeyFromPayload(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(payload);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return null;
            var type = doc.RootElement.TryGetProperty("documentType", out var t) ? t.GetString() : null;
            var number = doc.RootElement.TryGetProperty("documentNumber", out var n) ? n.GetString() : null;
            return string.IsNullOrWhiteSpace(number) ? null : Key(type, number);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
