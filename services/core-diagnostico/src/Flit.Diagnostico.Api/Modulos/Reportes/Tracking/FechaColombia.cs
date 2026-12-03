using System.Globalization;

namespace Flit.Diagnostico.Api.Modulos.Reportes.Tracking;

/// <summary>
/// Fechas del PDF en hora de Colombia (UTC-5, sin horario de verano): «DD/MM/YYYY HH:mm» y «DD/MM/YYYY».
/// <para>Portado de core-comparendos (<c>Infraestructura/Pdf/Seguimiento/FechaColombia.cs</c>, Feature B) a core-diagnostico (vía core-ict,
/// Feature B Oleada 5) sin referenciar esos servicios, y recortado a lo que se usa aquí (REX): si se corrige aquí, revisar también allá.</para>
/// </summary>
internal static class FechaColombia
{
    private static readonly TimeSpan Utc5 = TimeSpan.FromHours(-5);

    public static string FechaHora(DateTimeOffset instante) =>
        instante.ToOffset(Utc5).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    public static string Fecha(DateOnly dia) => dia.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    public static DateOnly Dia(DateTimeOffset instante) => DateOnly.FromDateTime(instante.ToOffset(Utc5).DateTime);
}
