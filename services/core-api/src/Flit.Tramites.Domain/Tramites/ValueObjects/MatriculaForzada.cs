using System.Globalization;
using System.Text.Json;

namespace Flit.Tramites.Domain.Tramites.ValueObjects;

/// <summary>
/// Marca de «matrícula forzada» de un trámite de Matrícula Inicial (paridad con el «Forzar Matrícula» de
/// FLIT 1): el Admin FLIT (SuperAdmin) deja seguir un trámite cuyo vehículo YA figura matriculado, y la
/// radicación deja de bloquearse por CF-03 (<see cref="VehicleStatePolicy"/>) SOLO para ese trámite.
///
/// <para>La marca vive en <c>procedure_instance_field_values</c> (sin DDL): clave
/// <see cref="FieldKey"/>, <c>value_text = "true"</c>, <c>source = "system"</c> y el quién/cuándo/VIN en
/// <c>value_json</c>. Es una clave de SISTEMA: <c>PatchFieldValuesHandler</c> rechaza que el cliente la
/// escriba, así que solo la fija el servidor tras comprobar el rol del llamador.</para>
///
/// <para>La marca queda atada al VIN con el que se forzó: si el VIN cambia después, deja de valer.</para>
/// </summary>
public static class MatriculaForzada
{
    /// <summary><c>field_key</c> de la marca.</summary>
    public const string FieldKey = "matricula_forzada";

    /// <summary><c>source</c> de la fila: solo la escribe el servidor.</summary>
    public const string Source = "system";

    /// <summary>422: el bloqueo del trámite no es de «ya matriculado» (o no hay bloqueo): no hay nada que forzar.</summary>
    public const string NoAplicaErrorCode = "FORZAR_MATRICULA_NO_APLICA";

    /// <summary>403: solo el Admin FLIT (SuperAdmin) puede forzar.</summary>
    public const string SoloSuperAdminErrorCode = "FORZAR_MATRICULA_SOLO_SUPERADMIN";

    /// <summary>Etiqueta del evento de bitácora (<c>dato_modificado</c>) que deja constancia de quién forzó.</summary>
    public const string EtiquetaBitacora = "Matrícula forzada";

    /// <summary>
    /// Forzable = el bloqueo es «ya matriculado»: RUNT <c>ACTIVO</c> o matrícula APROBADA en FLIT. NO lo son
    /// <c>DESCONOCIDO</c> (el RUNT no dio el dato: no hay certeza de nada que forzar) ni el organismo del RUNT
    /// no habilitado (otro código de error).
    /// </summary>
    public static bool EsForzable(string? vehicleStatus) =>
        string.Equals(vehicleStatus, VehicleStatePolicy.VehicleStatusActivoRunt, StringComparison.Ordinal)
        || string.Equals(vehicleStatus, VehicleStatePolicy.VehicleStatusAprobadoFlit, StringComparison.Ordinal);

    /// <summary>JSON que acompaña a la marca: quién la fijó, cuándo y sobre qué VIN.</summary>
    public static string SerializarDetalle(Guid? porUserId, DateTimeOffset en, string? vinNormalizado) =>
        JsonSerializer.Serialize(new
        {
            por = porUserId,
            en = en.ToString("O", CultureInfo.InvariantCulture),
            vin = vinNormalizado,
        });

    /// <summary>
    /// <c>true</c> si la fila de la marca vale para este trámite: valor <c>"true"</c>, escrita por el sistema y
    /// con el mismo VIN con el que se forzó. Sin VIN registrado en el detalle (marca sin atar) no vale.
    /// </summary>
    public static bool EstaVigente(string? valueText, string? valueJson, string? source, string? vinNormalizado)
    {
        if (!string.Equals(valueText, "true", StringComparison.Ordinal)
            || !string.Equals(source, Source, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(vinNormalizado)
            || string.IsNullOrWhiteSpace(valueJson))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(valueJson);
            return doc.RootElement.TryGetProperty("vin", out var vin)
                && vin.ValueKind == JsonValueKind.String
                && string.Equals(vin.GetString(), vinNormalizado, StringComparison.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
