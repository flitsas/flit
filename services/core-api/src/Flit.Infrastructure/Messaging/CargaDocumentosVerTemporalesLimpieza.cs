using Flit.Tramites.Application.UseCases.CargaDocumentos.Revision;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Flit.Infrastructure.Messaging;

/// <summary>
/// Épica #14676 (ruta «ver archivo») — al arrancar core-api borra los temporales descifrados que una ejecución anterior dejó en
/// <see cref="CargaDocumentosVerTemporales.Directorio"/> (proceso caído antes de cerrar el archivo) con más de una hora. Un fallo de
/// E/S solo se registra: no impide el arranque. El directorio es local al contenedor.
/// </summary>
internal sealed partial class CargaDocumentosVerTemporalesLimpieza(ILogger<CargaDocumentosVerTemporalesLimpieza> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            var borrados = CargaDocumentosVerTemporales.LimpiarResiduos(CargaDocumentosVerTemporales.EdadMaximaResiduo);
            if (borrados > 0)
                LogLimpieza(logger, borrados);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogLimpiezaFallida(logger, ex.GetType().Name);
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "Carga de documentos: {Borrados} temporal(es) descifrado(s) huérfano(s) borrado(s) al arrancar.")]
    private static partial void LogLimpieza(ILogger logger, int borrados);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Carga de documentos: no se pudieron limpiar los temporales descifrados al arrancar ({ExceptionType}).")]
    private static partial void LogLimpiezaFallida(ILogger logger, string exceptionType);
}
