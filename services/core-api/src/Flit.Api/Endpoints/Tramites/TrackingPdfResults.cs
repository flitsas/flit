using System.Text.RegularExpressions;
using Flit.Infrastructure.Documents.Tracking;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Flit.Api.Endpoints.Tramites;

/// <summary>
/// Épica #14781 — respuestas comunes de los tres endpoints de PDF de tracking. Textos exactos del contrato
/// (H-1 fallo de generación, H-2 fuera de alcance). Nunca se entrega un archivo parcial como éxito.
/// </summary>
internal static partial class TrackingPdfResults
{
    internal static IResult FueraDeAlcance(int status = StatusCodes.Status404NotFound) =>
        Results.Problem(
            statusCode: status,
            title: status == StatusCodes.Status403Forbidden ? "Forbidden" : "Not Found",
            detail: TrackingPdfMensajes.FueraDeAlcance);

    internal static IResult Archivo(
        ITrackingPdfGenerator generator, TrackingPdfContent content, string prefijo, ILogger logger)
    {
        byte[] pdf;
        try
        {
            pdf = generator.Generate(content);
        }
        catch (Exception ex)
        {
            // Sin datos del trámite en el log: puede traer nombres y documentos.
            LogFalloGeneracion(logger, ex.GetType().Name);
            return Results.Problem(
                statusCode: StatusCodes.Status500InternalServerError,
                title: "Internal Server Error",
                detail: TrackingPdfMensajes.FalloGeneracion);
        }

        return Results.File(pdf, "application/pdf", $"{prefijo}-{NombreSeguro(content.NombreArchivoBase ?? content.Header.Radicado)}.pdf");
    }

    internal static IResult FalloGeneracion() =>
        Results.Problem(
            statusCode: StatusCodes.Status500InternalServerError,
            title: "Internal Server Error",
            detail: TrackingPdfMensajes.FalloGeneracion);

    internal static string NombreSeguro(string radicado)
    {
        var limpio = NoPermitido().Replace(radicado ?? "", "_").Trim('_');
        return limpio.Length == 0 ? "sin-radicado" : limpio;
    }

    [GeneratedRegex(@"[^A-Za-z0-9._-]+")]
    private static partial Regex NoPermitido();

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo generar el PDF del tracking ({Tipo}).")]
    private static partial void LogFalloGeneracion(ILogger logger, string tipo);
}
