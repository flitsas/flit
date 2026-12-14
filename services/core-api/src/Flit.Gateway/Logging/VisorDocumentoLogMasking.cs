using Serilog.Events;

namespace Flit.Gateway.Logging;

/// <summary>
/// Bug #14912 (H-1) — el ticket del visor de documentos es una credencial que viaja en la RUTA
/// (<c>/api/v1/visor-documento/{ticket}/{nombre}</c>) y el nombre lleva radicado y placa: ninguno puede quedar en los logs.
/// Todo log de peticiones del Gateway pasa por aquí.
/// </summary>
public static class VisorDocumentoLogMasking
{
    public const string Prefijo = "/api/v1/visor-documento/";
    public const string Enmascarada = "/api/v1/visor-documento/***";

    /// <summary>La ruta con el ticket y el nombre reemplazados por <c>***</c> cuando es del visor; si no, intacta.</summary>
    public static string Mask(string? path) =>
        path is not null && path.StartsWith(Prefijo, StringComparison.OrdinalIgnoreCase) ? Enmascarada : path ?? string.Empty;

    /// <summary>Propiedades de la plantilla del log de petición de Serilog, con <c>RequestPath</c> enmascarada.</summary>
    public static IEnumerable<LogEventProperty> TemplateProperties(HttpContext context, string? requestPath, double elapsedMs, int statusCode) =>
    [
        new("RequestMethod", new ScalarValue(context.Request.Method)),
        new("RequestPath", new ScalarValue(Mask(requestPath ?? context.Request.Path.Value))),
        new("StatusCode", new ScalarValue(statusCode)),
        new("Elapsed", new ScalarValue(elapsedMs)),
    ];

    /// <summary>¿El evento (p. ej. «Proxying to …» de YARP) lleva la URL del visor en su mensaje o propiedades?</summary>
    public static bool LlevaTicket(LogEvent e)
    {
        foreach (var p in e.Properties.Values)
            if (p is ScalarValue { Value: string s }
                && s.Contains(Prefijo, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(s, Enmascarada, StringComparison.OrdinalIgnoreCase))
                return true;
        return e.MessageTemplate.Text.Contains(Prefijo, StringComparison.OrdinalIgnoreCase);
    }
}
