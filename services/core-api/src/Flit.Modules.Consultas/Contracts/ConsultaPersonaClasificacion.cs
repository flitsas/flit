namespace Flit.Tramites.Application.UseCases.Consultations;

/// <summary>Qué respondió una consulta de persona (conductor).</summary>
public enum RespuestaPersona
{
    /// <summary>El proveedor entregó el nombre.</summary>
    ConDatos,

    /// <summary>El proveedor respondió, pero no tiene el nombre de ese documento.</summary>
    SinDatos,

    /// <summary>No se pudo consultar (caída, timeout, 4xx/5xx, credencial vencida) o la solicitud no llegó al proveedor.</summary>
    Falla,
}

/// <summary>Regla pura y única de «con datos / sin datos / falla» para la consulta de persona.</summary>
public static class ConsultaPersonaClasificacion
{
    public static RespuestaPersona Clasificar(ConsultationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (result.Checks.Any(c => string.Equals(c.Status, "error", StringComparison.OrdinalIgnoreCase)))
            return RespuestaPersona.Falla;

        if (result.HydratedFields.Any(f =>
                string.Equals(f.FieldKey, "person_full_name", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(f.ValueText)))
        {
            return RespuestaPersona.ConDatos;
        }

        // Check «input»: faltó un dato de la solicitud; el proveedor no llegó a responder nada.
        return result.Checks.Any(c => string.Equals(c.Key, "input", StringComparison.Ordinal))
            ? RespuestaPersona.Falla
            : RespuestaPersona.SinDatos;
    }
}
