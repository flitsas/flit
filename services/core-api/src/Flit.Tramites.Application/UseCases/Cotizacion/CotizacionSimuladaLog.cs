using Microsoft.Extensions.Logging;

namespace Flit.Tramites.Application.UseCases.Cotizacion;

/// <summary>
/// Una línea por simulación (contrato F6 §3.6). Nunca la placa, los documentos ni un mensaje del proveedor. El id de
/// correlación va en el alcance de log de la petición.
/// </summary>
internal static partial class CotizacionSimuladaLog
{
    [LoggerMessage(EventId = 15310, Level = LogLevel.Information,
        Message = "Cotización simulada para {CompaniaId}, tipo {TipoTramiteId}, por {ActorId}: documento del comprador {ConComprador}, del vendedor {ConVendedor}, {Rubros}, en {DuracionMs} ms")]
    public static partial void Simulada(
        ILogger logger, Guid companiaId, Guid tipoTramiteId, Guid actorId, bool conComprador, bool conVendedor, string rubros, long duracionMs);

    [LoggerMessage(EventId = 15311, Level = LogLevel.Information,
        Message = "Cotización sin simular para {CompaniaId}, tipo {TipoTramiteId}, por {ActorId}: {Motivo}, en {DuracionMs} ms")]
    public static partial void Rechazada(ILogger logger, Guid? companiaId, Guid? tipoTramiteId, Guid actorId, string motivo, long duracionMs);
}
