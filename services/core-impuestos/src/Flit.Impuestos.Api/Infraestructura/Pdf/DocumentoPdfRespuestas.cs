using System.Globalization;
using System.Text.RegularExpressions;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain;

namespace Flit.Impuestos.Api.Infraestructura.Pdf;

/// <summary>Textos exactos del contrato (ProblemDetails <c>detail</c>) de los PDF de Impuestos (Feature B, Oleada 4).</summary>
public static class DocumentoPdfMensajes
{
    public const string IntentosFallo = "No se pudo generar el PDF de los intentos de la placa: fallo al armar el archivo.";
    public const string IntentosFuera = "No puedes descargar los intentos de esta placa: está fuera de tu alcance.";
    public const string AprovisionamientoFallo = "No se pudo generar el PDF del aprovisionamiento: fallo al armar el archivo.";
    public const string AprovisionamientoFuera = "No puedes descargar el aprovisionamiento de esta compañía: está fuera de tu alcance.";
}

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

/// <summary>
/// Ejecuta la lectura y el armado de un PDF con la MISMA semántica de errores que su pantalla (portado de core-comparendos,
/// <c>Infraestructura/Pdf/Documento/DocumentoPdfRespuestas.cs</c>): la regla 404 («no existe o no es de tu empresa») → H-2; CUALQUIER
/// otra regla (403 <c>EMPRESA_SOLO_SUPER_ADMIN</c>, 400 <c>EMPRESA_REQUERIDA</c>…) y todo lo que traduce <see cref="LoTraduceLaPantalla"/> pasa al manejador global con el MISMO cuerpo y
/// código que la pantalla; el tope o cualquier otro fallo → H-1 (500) sin detalle interno. Nunca un archivo parcial.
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
            // Sin datos en el log: pueden traer placas, nombres y documentos.
            LogFallo(logger, ex.GetType().Name);
            return Results.Problem(statusCode: StatusCodes.Status500InternalServerError, title: "Internal Server Error", detail: fallo);
        }
    }

    /// <summary>
    /// Lo que <see cref="ManejadorReglas"/> traduce para la pantalla (REX): cualquier regla (403, 400, 409…), la transición inválida,
    /// la escritura entre compañías, el permiso negado por la plataforma y los conflictos de base. Si salen dentro de la lectura del PDF
    /// (p. ej. la auditoría del Super Admin), el PDF responde lo mismo que la pantalla y no un 500.
    /// </summary>
    internal static bool LoTraduceLaPantalla(Exception ex) => ex is ReglaException or TransicionInvalida
        or Modulos.Comun.EscrituraEntreEmpresasException or Modulos.Usuarios.PermisoNegadoException
        or Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException
        or Microsoft.EntityFrameworkCore.DbUpdateException { InnerException: Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.CheckViolation } };

    /// <summary>Nombre de archivo seguro: solo letras, números, punto, guion y guion bajo.</summary>
    public static string NombreSeguro(string? nombre)
    {
        var limpio = NoPermitido().Replace(nombre ?? "", "-").Trim('-', '.');
        return limpio.Length == 0 ? "documento" : limpio;
    }

    /// <summary>Los primeros 8 caracteres de un id, para nombres de archivo y referencias (nunca la placa ni el NIT).</summary>
    public static string Corto(Guid id) => id.ToString("N", CultureInfo.InvariantCulture)[..8];

    /// <summary>Pesos colombianos sin decimales: «$ 1.234.567».</summary>
    public static string? Pesos(decimal? valor) =>
        valor is { } v ? "$ " + Math.Round(v, 0, MidpointRounding.AwayFromZero).ToString("N0", CultureInfo.InvariantCulture).Replace(',', '.') : null;

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo generar el PDF ({Tipo}).")]
    private static partial void LogFallo(ILogger logger, string tipo);

    [GeneratedRegex(@"[^A-Za-z0-9._-]+")]
    private static partial Regex NoPermitido();
}
