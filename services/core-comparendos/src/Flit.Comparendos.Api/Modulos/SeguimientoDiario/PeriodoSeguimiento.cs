using System.Globalization;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Calendario;
using Flit.Comparendos.Domain.Tiempo;

namespace Flit.Comparendos.Api.Modulos.SeguimientoDiario;

/// <summary>
/// Lo que cubre un seguimiento: desde un instante (incluido) hasta otro (excluido). Por defecto abre a las 8:00 a. m. del día hábil
/// anterior: así el lunes cubre el fin de semana y los festivos y ningún día queda sin revisar.
/// </summary>
/// <param name="HastaAhora">Va hasta este momento (lo normal); si no, hasta el cierre de un día pasado.</param>
/// <param name="DesdeElCorte">Empieza donde terminó el seguimiento anterior: se compara «con el corte anterior» y no con «el inicio del periodo».</param>
public sealed record PeriodoSeguimiento(DateTimeOffset Desde, DateTimeOffset Hasta, bool HastaAhora, bool DesdeElCorte)
{
    public const int MaxDias = 31;
    public static readonly TimeOnly HoraDeCorte = new(8, 0);

    /// <summary>El último día que cubre, en Colombia.</summary>
    public DateOnly Dia => ColombiaTime.DayOf(HastaAhora ? Hasta : Hasta.AddTicks(-1));

    /// <summary>¿Cubre lo de siempre, desde las 8:00 a. m. de ayer? Si no, el mensaje dice desde cuándo.</summary>
    public bool EsDeUnDia => Desde == En(Dia.AddDays(-1), HoraDeCorte);

    public static DateTimeOffset En(DateOnly dia, TimeOnly hora) => new DateTimeOffset(dia.ToDateTime(hora), ColombiaTime.Offset).ToUniversalTime();

    public static DateTimeOffset InicioPorDefecto(DateOnly dia, CalendarioHabil calendario)
    {
        ArgumentNullException.ThrowIfNull(calendario);
        var anterior = dia.AddDays(-1);
        while (!calendario.EsHabil(anterior))
            anterior = anterior.AddDays(-1);
        return En(anterior, HoraDeCorte);
    }

    /// <param name="desde">«aaaa-MM-ddTHH:mm» en hora de Colombia; vacío = las 8:00 a. m. del día hábil anterior.</param>
    /// <param name="hasta">Vacío o hoy = hasta ahora; una fecha pasada, hasta el cierre de ese día.</param>
    public static PeriodoSeguimiento Resolver(string? desde, DateOnly? hasta, DateTimeOffset ahora, CalendarioHabil calendario)
    {
        var hoy = ColombiaTime.DayOf(ahora);
        if (hasta > hoy)
            throw Invalido("La fecha final no puede ser posterior a hoy.");
        var hastaAhora = hasta is null || hasta == hoy;
        var dia = hasta ?? hoy;
        var fin = hastaAhora ? ahora : En(dia.AddDays(1), TimeOnly.MinValue);
        var porDefecto = InicioPorDefecto(dia, calendario);
        var inicio = porDefecto;
        if (!string.IsNullOrWhiteSpace(desde))
        {
            if (!DateTime.TryParseExact(desde.Trim(), ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
                throw Invalido("La fecha inicial va con su hora: aaaa-mm-ddThh:mm.");
            inicio = new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), ColombiaTime.Offset).ToUniversalTime();
        }

        if (inicio >= fin)
            throw Invalido("La fecha inicial debe ser anterior a la final.");
        // Se cuenta en días calendario: 31 días completos y la fracción del día en curso.
        if (dia.DayNumber - ColombiaTime.DayOf(inicio).DayNumber > MaxDias)
            throw Invalido($"El periodo máximo es de {MaxDias} días.");
        return new PeriodoSeguimiento(inicio, fin, hastaAhora, inicio == porDefecto);
    }

    private static ReglaException Invalido(string mensaje) => new("RANGO_INVALIDO", mensaje);
}
