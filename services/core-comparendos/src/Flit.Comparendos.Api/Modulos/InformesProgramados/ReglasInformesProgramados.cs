using System.Globalization;
using System.Text.RegularExpressions;
using Flit.Comparendos.Api.Modulos.ConsultasPersonalizadas;
using Flit.Comparendos.Api.Modulos.Plantillas;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Tiempo;

namespace Flit.Comparendos.Api.Modulos.InformesProgramados;

/// <summary>
/// Reglas del informe gerencial programado (Frente 6). La validación, los topes de destinatarios y la próxima ejecución son
/// las de <see cref="Programaciones"/> (Frente 7), llamadas tal cual: aquí solo está lo propio del informe.
/// </summary>
public static partial class ReglasInformes
{
    public const int MaxPorEmpresa = 10;
    public const string AsuntoPorDefecto = "Informe gerencial · {{empresa}} · {{fecha}}";
    public const string CuerpoPorDefecto = "Adjuntamos el informe gerencial de {{empresa}} ({{periodo}}).";
    public const string FalloGeneracion = "No se pudo generar el informe gerencial.";

    /// <summary>Cuánto puede atrasarse el trabajo y seguir contando el envío con la fecha en que estaba programado.</summary>
    internal static readonly TimeSpan AtrasoMaximo = TimeSpan.FromHours(6);

    public static ProgramacionValida Validar(GuardarInformeProgramadoRequest? p) =>
        Programaciones.Validar(p is null
            ? null
            : new GuardarProgramacionRequest(p.Id, Guid.Empty, p.Periodicidad, DiaSemana: null, p.DiaMes, p.Hora, p.Destinatarios, p.Activa, p.Cc, p.DiasSemana, p.Asunto, p.Cuerpo));

    public static DateTimeOffset Proxima(InformeProgramado p, DateTimeOffset ahora) =>
        Programaciones.ProximaConDias(p.Periodicidad, p.DiasSemana, p.DiaMes, p.Hora, ahora);

    private static bool DeLunesAHoy(string periodicidad, IReadOnlyCollection<int> dias) => periodicidad == Programaciones.Semanal && dias.Count == 1;

    /// <summary>Contrato, regla 2: semanal con UN día, de lunes a hoy; con varios días o mensual, del 1 del mes a hoy.</summary>
    public static (DateOnly Desde, DateOnly Hasta) PeriodoDelInforme(string periodicidad, IReadOnlyCollection<int> diasSemana, DateOnly hoy)
    {
        ArgumentNullException.ThrowIfNull(diasSemana);
        return (DeLunesAHoy(periodicidad, diasSemana) ? hoy.AddDays(-(((int)hoy.DayOfWeek + 6) % 7)) : new DateOnly(hoy.Year, hoy.Month, 1), hoy);
    }

    public static string PeriodoTexto(string periodicidad, IReadOnlyCollection<int> diasSemana)
    {
        ArgumentNullException.ThrowIfNull(diasSemana);
        return DeLunesAHoy(periodicidad, diasSemana) ? "De lunes a hoy" : "Del 1 del mes a hoy";
    }

    /// <summary>
    /// El «hoy» de un envío programado es el día de Colombia en que le tocaba salir: el trabajo corre cada 15 minutos, así que uno
    /// de las 23:50 sale pasada la medianoche y, con la fecha del reloj, llevaría la semana o el mes nuevos (un solo día). Si el
    /// trabajo estuvo parado más de <see cref="AtrasoMaximo"/>, vale la fecha de hoy.
    /// </summary>
    public static DateOnly FechaDelEnvio(DateTimeOffset programadoPara, DateTimeOffset ahora) =>
        DateOnly.FromDateTime(ColombiaTime.From(ahora - programadoPara <= AtrasoMaximo ? programadoPara : ahora).DateTime);

    /// <summary>«del 5 de octubre de 2026 al 9 de octubre de 2026»; si es un solo día, «el 5 de octubre de 2026».</summary>
    public static string PeriodoEnPalabras(DateOnly desde, DateOnly hasta) =>
        desde == hasta ? $"el {Formato.Fecha(hasta)}" : $"del {Formato.Fecha(desde)} al {Formato.Fecha(hasta)}";

    [GeneratedRegex(@"\{\{\s*(empresa|fecha|periodo)\s*\}\}", RegexOptions.IgnoreCase)]
    private static partial Regex Variable();

    private static Dictionary<string, string> Valores(string empresa, DateOnly desde, DateOnly hasta) => new(StringComparer.OrdinalIgnoreCase)
    {
        ["empresa"] = empresa,
        ["fecha"] = Formato.Fecha(hasta) ?? string.Empty,
        ["periodo"] = PeriodoEnPalabras(desde, hasta),
    };

    /// <summary>El asunto con sus variables, en texto plano y de una sola línea (se limpia también después de reemplazar).</summary>
    public static string Asunto(string? asunto, string empresa, DateOnly desde, DateOnly hasta)
    {
        var valores = Valores(empresa, desde, hasta);
        string Armar(string texto) => Variable().Replace(texto, m => valores[m.Groups[1].Value]);
        return CuerpoCorreo.LimpiarAsunto(Armar(CuerpoCorreo.LimpiarAsunto(asunto) ?? AsuntoPorDefecto)) ?? "Informe gerencial";
    }

    /// <summary>El cuerpo saneado (como el del Frente 7) con sus variables ya codificadas, en una sola pasada.</summary>
    public static string Cuerpo(string? cuerpo, string empresa, DateOnly desde, DateOnly hasta)
    {
        var valores = Valores(empresa, desde, hasta);
        return Variable().Replace(CuerpoCorreo.Sanear(string.IsNullOrWhiteSpace(cuerpo) ? CuerpoPorDefecto : cuerpo), m => CuerpoCorreo.Codificar(valores[m.Groups[1].Value]));
    }

    public static InformeProgramadoDto Dto(InformeProgramado p, string? programadoPor = null)
    {
        ArgumentNullException.ThrowIfNull(p);
        return new(p.Id, p.Periodicidad, p.DiaMes, p.DiasSemana, p.Hora.ToString("HH:mm", CultureInfo.InvariantCulture), p.Destinatarios, p.Cc, p.Asunto, p.Cuerpo,
            p.Activa, PeriodoTexto(p.Periodicidad, p.DiasSemana), p.UltimaEjecucion, p.ProximaEjecucion, p.UltimoResultado, programadoPor);
    }
}
