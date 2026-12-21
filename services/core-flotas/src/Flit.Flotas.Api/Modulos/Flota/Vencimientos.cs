namespace Flit.Flotas.Api.Modulos.Flota;

/// <summary>
/// Vencimientos de los documentos de un vehículo (seguro obligatorio y revisión técnico-mecánica): cuántos días faltan y en qué
/// estado queda cada uno. Port de <c>shared/vencimientos.ts</c> de Kyverum (ADR-0102).
/// </summary>
public static class Vencimientos
{
    /// <summary>Días de anticipación desde los que un documento se considera «por vencer».</summary>
    public const int AvisoDias = 30;

    /// <summary>Rango de fechas aceptado (mismo que Kyverum): años 2000 a 2100.</summary>
    public static readonly DateOnly Minima = new(2000, 1, 1);

    public static readonly DateOnly Maxima = new(2100, 12, 31);

    public static EstadoVencimiento Estado(DateOnly? vence, DateOnly hoy)
    {
        if (vence is not { } fecha)
            return new EstadoVencimiento(ClaveVencimiento.SinDato, null);
        var dias = fecha.DayNumber - hoy.DayNumber;
        var clave = dias < 0 ? ClaveVencimiento.Vencido : dias <= AvisoDias ? ClaveVencimiento.PorVencer : ClaveVencimiento.Vigente;
        return new EstadoVencimiento(clave, dias);
    }

    /// <summary>
    /// Fecha a partir de la cual aplica la primera revisión técnico-mecánica (Ley 2294 de 2023):
    /// 5 años desde la matrícula para servicio particular (automóvil/camioneta) y 2 años para servicio público o motocicleta.
    /// </summary>
    public static DateOnly? RtmAplicaDesde(DateOnly? fechaMatricula, string? tipoServicio, string? claseVehiculo)
    {
        if (fechaMatricula is not { } matricula)
            return null;
        var esPublico = !string.IsNullOrWhiteSpace(tipoServicio)
            && tipoServicio.Contains("PUBLIC", StringComparison.OrdinalIgnoreCase);
        var esMoto = !string.IsNullOrWhiteSpace(claseVehiculo)
            && claseVehiculo.Contains("MOTO", StringComparison.OrdinalIgnoreCase);
        return matricula.AddYears(esPublico || esMoto ? 2 : 5);
    }

    /// <summary>Estado de la RTM aplicando la regla normativa de primera revisión cuando aún no hay certificado vigente.</summary>
    public static EstadoVencimiento EstadoRtm(DateOnly? vence, DateOnly hoy, DateOnly? fechaMatricula, string? tipoServicio, string? claseVehiculo)
    {
        if (vence is not null)
            return Estado(vence, hoy);
        var aplicaDesde = RtmAplicaDesde(fechaMatricula, tipoServicio, claseVehiculo);
        if (aplicaDesde is { } inicio && hoy < inicio)
            return new EstadoVencimiento(ClaveVencimiento.NoAplicaAun, inicio.DayNumber - hoy.DayNumber);
        return new EstadoVencimiento(ClaveVencimiento.SinDato, null);
    }

    public static bool FechaValida(DateOnly? fecha) => fecha is null || (fecha >= Minima && fecha <= Maxima);

    /// <summary>¿Algún documento vencido? (filtro «vencidos» de la flota).</summary>
    public static bool AlgunoVencido(DateOnly? soat, DateOnly? rtm, DateOnly hoy) => soat < hoy || rtm < hoy;

    /// <summary>¿Ninguno vencido y alguno a <see cref="AvisoDias"/> días o menos? (filtro «por vencer»).</summary>
    public static bool AlgunoPorVencer(DateOnly? soat, DateOnly? rtm, DateOnly hoy) =>
        !AlgunoVencido(soat, rtm, hoy) && (soat <= hoy.AddDays(AvisoDias) || rtm <= hoy.AddDays(AvisoDias));
}

public enum ClaveVencimiento
{
    Vencido,
    PorVencer,
    Vigente,
    SinDato,
    NoAplicaAun,
}

public readonly record struct EstadoVencimiento(ClaveVencimiento Clave, int? Dias)
{
    /// <summary>Código estable para la API.</summary>
    public string Codigo => Clave switch
    {
        ClaveVencimiento.Vencido => "vencido",
        ClaveVencimiento.PorVencer => "por_vencer",
        ClaveVencimiento.Vigente => "vigente",
        ClaveVencimiento.NoAplicaAun => "no_aplica_aun",
        _ => "sin_dato",
    };
}
