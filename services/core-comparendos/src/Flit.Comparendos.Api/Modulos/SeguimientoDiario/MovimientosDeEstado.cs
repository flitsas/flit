using Flit.Comparendos.Domain.Modelo;

namespace Flit.Comparendos.Api.Modulos.SeguimientoDiario;

/// <summary>Algo que le pasó a un comparendo en el periodo. <paramref name="Tipo"/> nulo = se registró por primera vez.</summary>
internal sealed record EventoDeEstado(Guid Comparendo, TipoEventoTimeline? Tipo, DateTimeOffset En);

/// <summary>
/// Quién entró y quién salió, siguiendo el estado de cada comparendo evento por evento. Así siempre se cumple que los activos del inicio,
/// más los que entraron, menos los que salieron, son los activos del final. Una segunda inactivación de uno que ya estaba inactivo no
/// cuenta como salida, y uno que entra y sale en el mismo periodo aparece en las dos listas.
/// </summary>
internal static class MovimientosDeEstado
{
    /// <param name="activosAntes">De los comparendos de <paramref name="eventos"/>, los que estaban activos al empezar.</param>
    public static (List<EventoDeEstado> Entraron, List<EventoDeEstado> Salieron) Calcular(IEnumerable<EventoDeEstado> eventos, IReadOnlySet<Guid> activosAntes)
    {
        var entraron = new List<EventoDeEstado>();
        var salieron = new List<EventoDeEstado>();
        foreach (var delComparendo in eventos.GroupBy(e => e.Comparendo))
        {
            var activo = activosAntes.Contains(delComparendo.Key);
            foreach (var e in delComparendo.OrderBy(e => e.En).ThenBy(e => e.Tipo is null ? 0 : 1))
            {
                var queda = e.Tipo is null or TipoEventoTimeline.Reactivado;
                if (queda == activo)
                    continue;
                (queda ? entraron : salieron).Add(e);
                activo = queda;
            }
        }

        return (entraron, salieron);
    }
}
