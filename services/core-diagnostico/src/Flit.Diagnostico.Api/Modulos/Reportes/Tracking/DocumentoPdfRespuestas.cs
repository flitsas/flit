using System.Globalization;
using System.Text.RegularExpressions;
using Flit.Diagnostico.Api.Plataforma;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Diagnostico.Api.Modulos.Reportes.Tracking;

/// <summary>Textos exactos del contrato (ProblemDetails <c>detail</c>) de los PDF de tracking de Diagnóstico (Feature B, Oleada 5).</summary>
internal static class DocumentoPdfMensajes
{
    public const string SaneamientoFallo = "No se pudo generar el PDF del saneamiento: fallo al armar el archivo.";
    public const string SaneamientoFuera = "No puedes descargar este saneamiento: está fuera de tu alcance.";
    public const string VersionesFallo = "No se pudo generar el PDF de las versiones del dictamen: fallo al armar el archivo.";
    public const string VersionesFuera = "No puedes descargar las versiones del dictamen: está fuera de tu alcance.";
    public const string AuditoriaFallo = "No se pudo generar el PDF de la auditoría de consulta: fallo al armar el archivo.";
    public const string AuditoriaFuera = "No puedes descargar esta auditoría de consulta: está fuera de tu alcance.";
}

/// <summary>La lista supera el tope del PDF: nunca se entrega un archivo parcial (→ H-1).</summary>
internal sealed class DocumentoPdfDemasiadoGrandeException : Exception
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

/// <summary>
/// Ejecuta la lectura y el armado de un PDF con la MISMA semántica de errores que su pantalla (portado de core-impuestos, Feature B
/// Oleada 4, con la corrección de REX): la regla 404 de alcance («no existe o no es de tu empresa») → H-2;
/// todo lo que traduce <see cref="ManejadorReglas"/> (400 <c>FUENTE_INVALIDA</c>, 403, 409…) se relanza para que responda igual que
/// la pantalla; el tope o cualquier otro fallo → H-1 (500) sin detalle interno. Nunca un archivo parcial.
/// </summary>
internal static partial class DocumentoPdfRespuestas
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
        catch (ReglaException ex) when (EsFueraDeAlcance(ex))
        {
            return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Not Found", detail: fuera);
        }
        catch (Exception ex) when (LoTraduceLaPantalla(ex))
        {
            throw; // mismo cuerpo y código que la pantalla (manejador global)
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Sin datos en el log: pueden traer placas y nombres.
            LogFallo(logger, ex.GetType().Name);
            return Results.Problem(statusCode: StatusCodes.Status500InternalServerError, title: "Internal Server Error", detail: fallo);
        }
    }

    /// <summary>
    /// Solo el 404 de alcance («no existe o no es de tu empresa», <c>NO_ENCONTRADO</c>) es H-2. Un 404 que dice otra cosa (sin
    /// saneamiento, sin dictamen) NO está «fuera de tu alcance»: se relanza y responde igual que la pantalla (REX).
    /// </summary>
    internal static bool EsFueraDeAlcance(ReglaException ex) =>
        ex.Status == StatusCodes.Status404NotFound && string.Equals(ex.Codigo, CodigoFueraDeAlcance, StringComparison.Ordinal);

    internal const string CodigoFueraDeAlcance = "NO_ENCONTRADO";

    /// <summary>Lo que <see cref="ManejadorReglas"/> traduce para la pantalla: cualquier regla y los conflictos de base.</summary>
    internal static bool LoTraduceLaPantalla(Exception ex) => ex is ReglaException or DbUpdateConcurrencyException
        or DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.CheckViolation } };

    /// <summary>Nombre de archivo seguro: solo letras, números, punto, guion y guion bajo.</summary>
    public static string NombreSeguro(string? nombre)
    {
        var limpio = NoPermitido().Replace(nombre ?? "", "-").Trim('-', '.');
        return limpio.Length == 0 ? "documento" : limpio;
    }

    /// <summary>Los primeros 8 caracteres de un id, para nombres de archivo (nunca la placa).</summary>
    public static string Corto(Guid id) => id.ToString("N", CultureInfo.InvariantCulture)[..8];

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo generar el PDF de tracking ({Tipo}).")]
    private static partial void LogFallo(ILogger logger, string tipo);

    [GeneratedRegex(@"[^A-Za-z0-9._-]+")]
    private static partial Regex NoPermitido();
}
