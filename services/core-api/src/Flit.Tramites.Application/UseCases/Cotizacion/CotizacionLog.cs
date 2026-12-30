using Microsoft.Extensions.Logging;

namespace Flit.Tramites.Application.UseCases.Cotizacion;

/// <summary>
/// Solo identificadores internos y códigos. La excepción se reduce a su tipo: su texto puede traer la placa o el
/// documento que se consultó (SF-12).
/// </summary>
internal static partial class CotizacionLog
{
    [LoggerMessage(EventId = 15301, Level = LogLevel.Information,
        Message = "Cotización {TramiteId} de {TenantId}: consulta {Consulta} respondió {Estado} en {DuracionMs} ms")]
    public static partial void Consulta(ILogger logger, Guid? tramiteId, Guid tenantId, string consulta, string estado, long duracionMs);

    [LoggerMessage(EventId = 15302, Level = LogLevel.Warning,
        Message = "Cotización {TramiteId} de {TenantId}: consulta {Consulta} falló con {TipoExcepcion} en {DuracionMs} ms")]
    public static partial void ConsultaFallida(ILogger logger, Guid? tramiteId, Guid tenantId, string consulta, string tipoExcepcion, long duracionMs);
}
