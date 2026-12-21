namespace Flit.Iruc.Api.Habilitaciones;

internal static partial class IrucLog
{
    [LoggerMessage(EventId = 8101, Level = LogLevel.Warning, Message = "No se pudo leer el contador de cupo de {Servicio}")]
    public static partial void ContadorNoLeido(ILogger logger, string servicio, Exception ex);

    [LoggerMessage(EventId = 8102, Level = LogLevel.Warning, Message = "El contador de cupos no respondió al sincronizar {Servicio}; se repara en la próxima consulta")]
    public static partial void ContadorNoSincronizado(ILogger logger, string servicio, Exception ex);

    [LoggerMessage(EventId = 8103, Level = LogLevel.Warning, Message = "No se pudo devolver el cupo reservado de {Servicio}; queda para conciliar")]
    public static partial void CupoNoDevuelto(ILogger logger, string servicio, Exception ex);

    [LoggerMessage(EventId = 8104, Level = LogLevel.Error, Message = "No se pudo registrar el consumo de {Servicio}")]
    public static partial void ConsumoNoGuardado(ILogger logger, string servicio, Exception ex);

    // Sin la excepción: el mensaje de un fallo de envío puede traer el correo del destinatario (Habeas Data).
    [LoggerMessage(EventId = 8107, Level = LogLevel.Warning, Message = "El aviso de recarga {AvisoId} no se pudo entregar ({Tipo}); se reintenta ({Intentos} intentos)")]
    public static partial void AvisoRecargaNoEntregado(ILogger logger, Guid avisoId, string tipo, int intentos);

    [LoggerMessage(EventId = 8108, Level = LogLevel.Error, Message = "Falló un ciclo del despachador de avisos de recarga ({Tipo})")]
    public static partial void CicloAvisosRecargaFallido(ILogger logger, string tipo);

    [LoggerMessage(EventId = 8105, Level = LogLevel.Warning, Message = "El aviso {AvisoId} no se pudo entregar; se reintenta ({Intentos} intentos)")]
    public static partial void AvisoNoEntregado(ILogger logger, Guid avisoId, int intentos, Exception ex);

    [LoggerMessage(EventId = 8106, Level = LogLevel.Error, Message = "Falló un ciclo del despachador de avisos de cupo")]
    public static partial void CicloAvisosFallido(ILogger logger, Exception ex);

    [LoggerMessage(EventId = 8107, Level = LogLevel.Information, Message = "Econtrato cargado en la habilitación {HabilitacionId} por {Usuario}")]
    public static partial void EcontratoCargado(ILogger logger, Guid habilitacionId, string usuario);

    [LoggerMessage(EventId = 8108, Level = LogLevel.Information, Message = "Econtrato de la habilitación {HabilitacionId} descargado por {Usuario}")]
    public static partial void EcontratoDescargado(ILogger logger, Guid habilitacionId, string usuario);
    [LoggerMessage(EventId = 8107, Level = LogLevel.Warning, Message = "El envío {EnvioId} no salió (intento {Intentos}, {Causa})")]
    public static partial void EnvioNoEntregado(ILogger logger, Guid envioId, int intentos, string causa);

    [LoggerMessage(EventId = 8108, Level = LogLevel.Information, Message = "Envío {EnvioId} omitido: sin filas o programación pausada")]
    public static partial void EnvioOmitido(ILogger logger, Guid envioId);

    [LoggerMessage(EventId = 8109, Level = LogLevel.Error, Message = "Falló un ciclo del despachador de envíos programados ({Causa})")]
    public static partial void CicloEnviosFallido(ILogger logger, string causa);
}
