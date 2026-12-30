using Microsoft.Extensions.Logging;

namespace Flit.Tramites.Application.UseCases.Cotizacion;

/// <summary>
/// Solo identificadores internos y códigos. La excepción se reduce a su tipo: su texto puede traer la placa o el
/// documento que se consultó (SF-12).
/// </summary>
internal static partial class CotizacionLog
{
    /// <summary>Estados y motivos de los rubros, sin valores.</summary>
    public static string Resumen(IEnumerable<QuoteLineDto> rubros) =>
        string.Join(' ', rubros.Select(l => l.ReasonCode is null ? $"{l.Concept}={l.Status}" : $"{l.Concept}={l.Status}:{l.ReasonCode}"));

    [LoggerMessage(EventId = 15301, Level = LogLevel.Information,
        Message = "Cotización {TramiteId} de {TenantId}: consulta {Consulta} respondió {Estado} en {DuracionMs} ms")]
    public static partial void Consulta(ILogger logger, Guid? tramiteId, Guid tenantId, string consulta, string estado, long duracionMs);

    [LoggerMessage(EventId = 15302, Level = LogLevel.Warning,
        Message = "Cotización {TramiteId} de {TenantId}: consulta {Consulta} falló con {TipoExcepcion} en {DuracionMs} ms")]
    public static partial void ConsultaFallida(ILogger logger, Guid? tramiteId, Guid tenantId, string consulta, string tipoExcepcion, long duracionMs);

    [LoggerMessage(EventId = 15304, Level = LogLevel.Information,
        Message = "Cotización {TramiteId} de {TenantId}: guardada en {DuracionMs} ms por {ActorId}, {Rubros}")]
    public static partial void Guardada(ILogger logger, Guid tramiteId, Guid tenantId, Guid actorId, string rubros, long duracionMs);

    [LoggerMessage(EventId = 15305, Level = LogLevel.Information,
        Message = "Cotización {TramiteId} de {TenantId}: no se guardó, {Motivo}, en {DuracionMs} ms, pedida por {ActorId}")]
    public static partial void Rechazada(ILogger logger, Guid tramiteId, Guid tenantId, Guid actorId, string motivo, long duracionMs);
}
