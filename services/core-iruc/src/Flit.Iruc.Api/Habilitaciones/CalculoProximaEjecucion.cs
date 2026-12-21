namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>
/// Cuándo sale el próximo correo de una programación (HU #15173). La hora y los días son de Colombia (America/Bogota, UTC-5 sin
/// horario de verano); el resultado se devuelve en UTC, que es como se guarda.
/// </summary>
public static class CalculoProximaEjecucion
{
    /// <summary>La primera ejecución estrictamente posterior a <paramref name="despuesDe"/>.</summary>
    public static DateTimeOffset Siguiente(
        Periodicidad periodicidad, IReadOnlyList<int> diasSemana, int? diaMes, TimeOnly hora, DateTimeOffset despuesDe)
    {
        ArgumentNullException.ThrowIfNull(diasSemana);
        var hoy = DateOnly.FromDateTime(despuesDe.ToOffset(ReglasConsulta.ZonaColombia).DateTime);

        // 62 días cubren dos meses completos: siempre hay al menos una ocurrencia posterior.
        for (var i = 0; i <= 62; i++)
        {
            var dia = hoy.AddDays(i);
            var toca = periodicidad switch
            {
                Periodicidad.Semanal => diasSemana.Contains(DiaIso(dia)),
                // Un día que el mes no tiene (31 en febrero) cae en su último día.
                Periodicidad.Mensual => dia.Day == Math.Min(diaMes ?? 1, DateTime.DaysInMonth(dia.Year, dia.Month)),
                _ => true,
            };
            if (!toca)
                continue;
            var instante = new DateTimeOffset(dia.ToDateTime(hora, DateTimeKind.Unspecified), ReglasConsulta.ZonaColombia);
            if (instante > despuesDe)
                return instante.ToUniversalTime();
        }

        throw new ArgumentException("La programación no tiene días de ejecución.", nameof(diasSemana));
    }

    private static int DiaIso(DateOnly dia) => dia.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)dia.DayOfWeek;
}
