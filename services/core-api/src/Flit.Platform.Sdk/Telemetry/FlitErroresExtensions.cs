using Microsoft.AspNetCore.Diagnostics;

namespace Flit.Api.Telemetry;

/// <summary>
/// Respuesta única para los errores no controlados: un <c>application/problem+json</c> sin el tipo de la excepción, su
/// mensaje ni la pila, sea cual sea el nombre del ambiente. El detalle queda en el log, con el mismo
/// <c>X-Correlation-Id</c> que recibe quien llamó.
/// </summary>
public static class FlitErroresExtensions
{
    /// <summary>Va justo después de <c>UseFlitCorrelationId</c> y antes del resto del pipeline.</summary>
    public static IApplicationBuilder UseFlitErrores(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseExceptionHandler(new ExceptionHandlerOptions
        {
            // Un cuerpo ilegible o un parámetro ausente es un error de quien llama (400), no del servicio.
            StatusCodeSelector = ex => ex is BadHttpRequestException bad
                ? bad.StatusCode
                : StatusCodes.Status500InternalServerError,
            ExceptionHandler = ResponderAsync,
        });
    }

    private static Task ResponderAsync(HttpContext context)
    {
        var delCliente = context.Response.StatusCode < StatusCodes.Status500InternalServerError;
        return context.Response.WriteAsJsonAsync(
            new
            {
                title = delCliente ? "Bad Request" : "Internal Server Error",
                status = context.Response.StatusCode,
                detail = delCliente
                    ? "La solicitud está incompleta o no tiene el formato esperado."
                    : "No se pudo completar la operación. Intente de nuevo en unos minutos.",
            },
            options: null,
            contentType: "application/problem+json",
            context.RequestAborted);
    }
}
