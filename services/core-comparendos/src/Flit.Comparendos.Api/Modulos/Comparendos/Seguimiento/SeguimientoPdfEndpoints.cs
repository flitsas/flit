using System.Text.RegularExpressions;
using Flit.Comparendos.Api.Infraestructura.Pdf.Seguimiento;
using Flit.Comparendos.Api.Plataforma;

namespace Flit.Comparendos.Api.Modulos.Comparendos.Seguimiento;

/// <summary>
/// <c>GET /api/v1/comparendos/comparendos/{id}/seguimiento/pdf</c>: el PDF de seguimiento del comparendo (línea de tiempo,
/// cambios de datos, conductor y solicitudes de cambio de contraventor). Mismo permiso (<c>BandejaVer</c>) y mismo aislamiento
/// por empresa que <c>/timeline</c> y <c>/cambios</c>; sin permiso nuevo. Errores con el texto exacto del contrato: H-2 (404) y
/// H-1 (500). Nunca se entrega un archivo parcial como éxito.
/// </summary>
public static partial class SeguimientoPdfEndpoints
{
    public static void Map(RouteGroupBuilder api) =>
        api.MapGet("/comparendos/{id:guid}/seguimiento/pdf", Pdf).RequirePermiso(Permisos.BandejaVer).DescargaSegura();

    private static async Task<IResult> Pdf(Guid id, SeguimientoPdfServicio servicio, ILoggerFactory loggers, CancellationToken ct)
    {
        try
        {
            var (pdf, numero) = await servicio.GenerarAsync(id, ct).ConfigureAwait(false);
            return Results.File(pdf, "application/pdf", $"seguimiento-{NombreSeguro(numero)}.pdf");
        }
        catch (ReglaException ex) when (ex.Status == StatusCodes.Status404NotFound)
        {
            return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Not Found", detail: SeguimientoMensajes.FueraDeAlcance);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Sin datos del comparendo en el log: pueden traer nombres y documentos.
            LogFalloGeneracion(loggers.CreateLogger("SeguimientoPdf"), ex.GetType().Name);
            return Results.Problem(statusCode: StatusCodes.Status500InternalServerError, title: "Internal Server Error", detail: SeguimientoMensajes.FalloGeneracion);
        }
    }

    /// <summary>Nombre de archivo seguro: solo letras, números, punto, guion y guion bajo.</summary>
    internal static string NombreSeguro(string? numero)
    {
        var limpio = NoPermitido().Replace(numero ?? "", "_").Trim('_');
        return limpio.Length == 0 ? "comparendo" : limpio;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo generar el PDF del seguimiento ({Tipo}).")]
    private static partial void LogFalloGeneracion(ILogger logger, string tipo);

    [GeneratedRegex(@"[^A-Za-z0-9._-]+")]
    private static partial Regex NoPermitido();
}
