namespace Flit.Flotas.Api.Plataforma;

/// <summary>
/// Hora de Colombia (America/Bogota). La imagen de runtime (Alpine) no trae la base de zonas horarias, y ahí
/// <c>FindSystemTimeZoneById</c> lanza <c>TimeZoneNotFoundException</c>. Colombia está en UTC-5 todo el año (sin horario de verano), así que sin la zona del
/// sistema se usa un desfase fijo equivalente.
/// </summary>
internal static class ZonaBogota
{
    public static readonly TimeZoneInfo Zona =
        TimeZoneInfo.TryFindSystemTimeZoneById("America/Bogota", out var z) ? z : TimeZoneInfo.CreateCustomTimeZone("America/Bogota", TimeSpan.FromHours(-5), "Colombia", "Colombia");

    public static DateTime Local(DateTimeOffset instante) => TimeZoneInfo.ConvertTime(instante, Zona).DateTime;

    public static DateOnly Hoy(TimeProvider reloj) => DateOnly.FromDateTime(Local(reloj.GetUtcNow()));
}
