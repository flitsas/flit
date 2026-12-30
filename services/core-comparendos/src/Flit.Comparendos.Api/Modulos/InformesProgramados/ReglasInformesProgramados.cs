using System.Globalization;
using System.Text.RegularExpressions;
using Flit.Comparendos.Api.Modulos.ConsultasPersonalizadas;
using Flit.Comparendos.Api.Modulos.Plantillas;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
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
    public const string AsuntoSeguimiento = "Seguimiento de Comparendos · {{empresa}} · {{fecha}}";
    public const string FalloGeneracion = "No se pudo generar el informe gerencial.";

    /// <summary>Cuánto puede atrasarse el trabajo y seguir contando el envío con la fecha en que estaba programado.</summary>
    internal static readonly TimeSpan AtrasoMaximo = TimeSpan.FromHours(6);

    public static ProgramacionValida Validar(GuardarInformeProgramadoRequest? p, string tipo = InformeProgramado.Gerencial)
    {
        // El seguimiento cubre pocos días y su texto es el mensaje del día: ni mensual ni con un cuerpo propio.
        if (tipo == InformeProgramado.Seguimiento && p is not null)
            p = p.Periodicidad == Programaciones.Mensual ? throw new ReglaException("PERIODICIDAD_INVALIDA", "El seguimiento se programa por días de la semana.") : p with { Cuerpo = null };
        return Programaciones.Validar(p is null
            ? null
            : new GuardarProgramacionRequest(p.Id, Guid.Empty, p.Periodicidad, DiaSemana: null, p.DiaMes, p.Hora, p.Destinatarios, p.Activa, p.Cc, p.DiasSemana, p.Asunto, p.Cuerpo));
    }

    public static DateTimeOffset Proxima(InformeProgramado p, DateTimeOffset ahora) =>
        Programaciones.ProximaConDias(p.Periodicidad, p.DiasSemana, p.DiaMes, p.Hora, ahora);

    private static bool UltimosSieteDias(string periodicidad, IReadOnlyCollection<int> diasSemana) => periodicidad == Programaciones.Semanal && diasSemana.Count == 1;

    /// <summary>Contrato, regla 2: semanal con UN día, los últimos 7 días terminando hoy; con varios días o mensual, los últimos 30.</summary>
    public static (DateOnly Desde, DateOnly Hasta) PeriodoDelInforme(string periodicidad, IReadOnlyCollection<int> diasSemana, DateOnly hoy)
    {
        ArgumentNullException.ThrowIfNull(diasSemana);
        return (hoy.AddDays(UltimosSieteDias(periodicidad, diasSemana) ? -6 : -29), hoy);
    }

    public static string PeriodoTexto(string periodicidad, IReadOnlyCollection<int> diasSemana)
    {
        ArgumentNullException.ThrowIfNull(diasSemana);
        return UltimosSieteDias(periodicidad, diasSemana) ? "Los últimos 7 días" : "Los últimos 30 días";
    }

    /// <summary>
    /// El «hoy» de un envío programado es el día de Colombia en que le tocaba salir: el trabajo corre cada 15 minutos, así que uno
    /// de las 23:50 sale pasada la medianoche y, con la fecha del reloj, llevaría el periodo corrido un día. Si el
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
    public static string Asunto(string? asunto, string empresa, DateOnly desde, DateOnly hasta, string porDefecto = AsuntoPorDefecto)
    {
        var valores = Valores(empresa, desde, hasta);
        string Armar(string texto) => Variable().Replace(texto, m => valores[m.Groups[1].Value]);
        return CuerpoCorreo.LimpiarAsunto(Armar(CuerpoCorreo.LimpiarAsunto(asunto) ?? porDefecto)) ?? (porDefecto == AsuntoSeguimiento ? "Seguimiento de Comparendos" : "Informe gerencial");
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
            p.Activa, p.Tipo == InformeProgramado.Seguimiento ? "Desde el envío anterior" : PeriodoTexto(p.Periodicidad, p.DiasSemana), p.UltimaEjecucion, p.ProximaEjecucion, p.UltimoResultado, programadoPor);
    }
}
