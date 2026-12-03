using System.Globalization;

namespace Flit.Diagnostico.Api.Modulos.Reportes.Tracking;

/// <summary>Fechas del PDF en hora de Colombia (UTC-5, sin horario de verano): «DD/MM/YYYY HH:mm».</summary>
internal static class FechaColombia
{
    private static readonly TimeSpan Utc5 = TimeSpan.FromHours(-5);

    public static string FechaHora(DateTimeOffset instante) =>
        instante.ToOffset(Utc5).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Miles con punto («1.745») como en es-CO; el runtime corre en modo invariante y no trae esa cultura.</summary>
    private static string MilesConPunto(int n) => n.ToString("N0", CultureInfo.InvariantCulture).Replace(',', '.');

    public static string Fecha(DateOnly dia) => dia.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    public static DateOnly Dia(DateTimeOffset instante) => DateOnly.FromDateTime(instante.ToOffset(Utc5).DateTime);

    /// <summary>
    /// «12 días después de la infracción» como <c>narracionDesdeInfraccion</c> (frontend-comparendos/components/detalle/narracion.ts):
    /// días calendario de Colombia. Sin fecha de imposición o con un evento anterior a ella, no dice nada.
    /// <para>Portado de core-comparendos (<c>Infraestructura/Pdf/Seguimiento/FechaColombia.cs</c>, Feature B) a core-diagnostico (vía core-ict, Feature B Oleada 5) sin referenciar esos servicios: si se corrige aquí, revisar también allá.</para>
/// </summary>
    public static string? NarracionDesdeInfraccion(DateOnly? fechaImposicion, DateTimeOffset ocurridoEn)
    {
        if (fechaImposicion is not { } imposicion)
            return null;
        var dias = Dia(ocurridoEn).DayNumber - imposicion.DayNumber;
        if (dias < 0)
            return null;
        if (dias == 0)
            return "el mismo día de la infracción";
        return dias == 1 ? "1 día después de la infracción" : $"{MilesConPunto(dias)} días después de la infracción";
    }
}
