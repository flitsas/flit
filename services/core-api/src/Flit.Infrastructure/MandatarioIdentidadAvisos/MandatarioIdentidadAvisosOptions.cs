using System.Globalization;

namespace Flit.Infrastructure.MandatarioIdentidadAvisos;

/// <summary>
/// HU #14790 — configuración por ambiente de los avisos diarios de vencimiento de la identidad del mandatario
/// (sección <c>MandatarioIdentidadAvisos</c>). La hora es hora de Colombia (America/Bogota, huso fijo -05:00: ver
/// <c>ColombiaTime</c>); no se configura el huso porque la plataforma corre sin ICU.
/// </summary>
public sealed class MandatarioIdentidadAvisosOptions
{
    public const string SectionName = "MandatarioIdentidadAvisos";

    /// <summary>Hora de envío por defecto (HH:mm, hora de Colombia).</summary>
    public const string DefaultHoraEnvio = "07:00";

    /// <summary>Apagar el job en un ambiente sin tocar el código.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Hora local (Colombia) a partir de la cual corre el aviso del día, formato <c>HH:mm</c>.</summary>
    public string HoraEnvio { get; set; } = DefaultHoraEnvio;

    /// <summary>Hora configurada; si el valor no es un <c>HH:mm</c> válido se usa el default (07:00), sin lanzar.</summary>
    public TimeOnly HoraEnvioLocal =>
        TimeOnly.TryParseExact(HoraEnvio?.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var hora)
            ? hora
            : TimeOnly.ParseExact(DefaultHoraEnvio, "HH:mm", CultureInfo.InvariantCulture);
}
