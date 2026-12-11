using System.Text.RegularExpressions;
using Flit.Comparendos.Api.Plataforma;

namespace Flit.Comparendos.Api.Infraestructura.Pdf.Documento;

/// <summary>La lista supera el tope del PDF: nunca se entrega un archivo parcial (→ H-1).</summary>
public sealed class DocumentoPdfDemasiadoGrandeException : Exception
{
    public DocumentoPdfDemasiadoGrandeException()
        : base("La lista supera el tope del PDF.")
    {
    }

    public DocumentoPdfDemasiadoGrandeException(string message)
        : base(message)
    {
    }

    public DocumentoPdfDemasiadoGrandeException(string message, Exception inner)
        : base(message, inner)
    {
    }
}

/// <summary>Textos exactos del contrato (ProblemDetails <c>detail</c>) de los PDF de la Oleada 3.</summary>
public static class DocumentoPdfMensajes
{
    public const string MensajeFallo = "No se pudo generar el PDF del mensaje: fallo al armar el archivo.";
    public const string MensajeFuera = "No puedes descargar este mensaje: está fuera de tu alcance.";
    public const string OcrFallo = "No se pudo generar el PDF del documento: fallo al armar el archivo.";
    public const string OcrFuera = "No puedes descargar este documento: está fuera de tu alcance.";
}

/// <summary>
/// Ejecuta la lectura y el armado de un PDF de la Oleada 3 con la MISMA semántica de errores que su pantalla:
/// la regla «no existe o no es de tu empresa» (404) → H-2; CUALQUIER otra regla (p. ej. el 403 de capacidad OCR apagada) se deja
/// pasar al manejador global, que responde con el MISMO cuerpo y código que la pantalla (el PDF de seguimiento la convertía en 500:
/// aquí no); el tope o cualquier otro fallo → H-1 (500) sin detalle interno. Nunca un archivo parcial.
/// </summary>
public static partial class DocumentoPdfRespuestas
{
    /// <summary>Tope duro de filas por lista (contrato de la Feature B).</summary>
    public const int TopeFilas = 5000;

    public static async Task<IResult> EjecutarAsync(
        Func<Task<(DocumentoPdf Documento, string NombreArchivo)>> leer,
        IDocumentoPdfGenerador generador,
        string fallo,
        string fuera,
        ILogger logger,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(leer);
        ArgumentNullException.ThrowIfNull(generador);
        try
        {
            var (documento, nombre) = await leer().ConfigureAwait(false);
            var pdf = generador.Generar(documento, DateTimeOffset.UtcNow);
            return Results.File(pdf, "application/pdf", $"{NombreSeguro(nombre)}.pdf");
        }
        catch (ReglaException ex) when (ex.Status == StatusCodes.Status404NotFound)
        {
            return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Not Found", detail: fuera);
        }
        catch (ReglaException)
        {
            throw; // mismo cuerpo y código que la pantalla (manejador global)
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Sin datos en el log: pueden traer nombres, correos y documentos.
            LogFallo(logger, ex.GetType().Name);
            return Results.Problem(statusCode: StatusCodes.Status500InternalServerError, title: "Internal Server Error", detail: fallo);
        }
    }

    /// <summary>Nombre de archivo seguro: solo letras, números, punto, guion y guion bajo.</summary>
    public static string NombreSeguro(string? nombre)
    {
        var limpio = NoPermitido().Replace(nombre ?? "", "-").Trim('-', '.');
        return limpio.Length == 0 ? "documento" : limpio;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo generar el PDF ({Tipo}).")]
    private static partial void LogFallo(ILogger logger, string tipo);

    [GeneratedRegex(@"[^A-Za-z0-9._-]+")]
    private static partial Regex NoPermitido();
}
