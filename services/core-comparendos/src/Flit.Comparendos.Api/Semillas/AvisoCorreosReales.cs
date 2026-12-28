namespace Flit.Comparendos.Api.Semillas;

/// <summary>
/// Al arrancar, avisa si los correos reales de los organismos no corresponden al ambiente. En producción sin ellos nada falla: muchas cartas
/// saldrían a otra dirección (casi siempre la judicial) y nadie lo notaría. Producción es la que lee el buzón sin restricción.
/// </summary>
internal static partial class AvisoCorreosReales
{
    internal static void Revisar(ILogger logger, IConfiguration configuration)
    {
        var produccion = bool.TryParse(configuration["Comparendos:Buzon:Produccion"], out var p) && p;
        var reales = Modulos.Modulos.UsaCorreosReales(configuration);
        if (produccion && !reales)
            Faltan(logger);
        else if (reales && !produccion)
            Sobran(logger);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Este ambiente es de producción (Comparendos:Buzon:Produccion=true) y no tiene Comparendos:Organismos:CorreosReales=true: las cartas a los organismos salen a los correos del catálogo y no a los de peticiones del directorio.")]
    private static partial void Faltan(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Comparendos:Organismos:CorreosReales=true en un ambiente que no es de producción: una carta de prueba le llegaría a una secretaría de tránsito de verdad.")]
    private static partial void Sobran(ILogger logger);
}
