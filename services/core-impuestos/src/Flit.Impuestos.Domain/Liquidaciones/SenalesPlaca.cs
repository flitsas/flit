namespace Flit.Impuestos.Domain.Liquidaciones;

/// <summary>Señal de una vigencia en el detalle de la placa (HU #14959 B11; D9.1, D3=c, D5, D18).</summary>
public enum TipoSenalVigencia
{
    Vencida,
    ReciboPorVencer,
    SinFechaLimite,
    DeudaCambio,
    Indeterminada,
    CoactivoOEmbargo,
}

/// <summary>
/// Una vigencia de una ejecución, solo con lo que usan las señales. <c>Total</c> null = sin dato del portal.
/// <c>ConProcesoFiscal</c>: la vigencia trae <c>fiscalProcesses</c> no vacío.
/// </summary>
public sealed record VigenciaParaSenales(int Periodo, decimal? Total, DateOnly? FechaLimite, bool ConProcesoFiscal = false);

/// <summary>Un aviso del portal (<c>result.warnings</c>) con su vigencia, si la trae.</summary>
public sealed record AvisoParaSenales(string Codigo, int? Periodo);

/// <summary>
/// Una ejecución de la placa para evaluar señales. <paramref name="Propietario"/> es el documento ya descifrado en el servidor;
/// solo se compara y nunca sale de la regla.
/// </summary>
public sealed record EjecucionParaSenales(
    bool Exitosa,
    string? ResultadoStatus,
    int? AnioConsulta,
    IReadOnlyList<VigenciaParaSenales> Vigencias,
    IReadOnlyList<AvisoParaSenales> Avisos,
    string? Propietario);

public sealed record SenalVigencia(TipoSenalVigencia Tipo, string Texto, int? Dias = null);

/// <summary>Señales de una ejecución: por vigencia (año) y el cambio de propietario frente a la anterior.</summary>
public sealed record SenalesEjecucion(IReadOnlyDictionary<int, IReadOnlyList<SenalVigencia>> PorVigencia, bool CambioPropietario)
{
    public IReadOnlyList<SenalVigencia> De(int periodo) => PorVigencia.TryGetValue(periodo, out var s) ? s : [];
}

/// <summary>
/// Regla pura de las señales del detalle de la placa (plan §2h, B11). Recibe las ejecuciones en orden cronológico (la más antigua
/// primero) y devuelve sus señales en el mismo orden:
/// <list type="bullet">
///   <item>VENCIDA y RECIBO_POR_VENCER solo en la última ejecución exitosa: <c>dueDate &lt; hoy</c>, o <c>0 ≤ dueDate − hoy ≤ ventana</c>.</item>
///   <item>SIN_FECHA_LIMITE cuando el portal no trae <c>dueDate</c> (Meta, Nariño, Quindío, Norte de Santander).</item>
///   <item>DEUDA_CAMBIO si el total difiere del de la ejecución exitosa anterior que traía la vigencia; null no se compara.</item>
///   <item>INDETERMINADA (D18) en la vigencia que la siguiente ejecución exitosa con deuda ya no trae y es más vieja que
///   <c>año(consultedAt) − 5</c>: «prescripción probable». La reutiliza el conciliador de F3.</item>
///   <item>COACTIVO_O_EMBARGO por los warnings <c>period_not_liquidable</c> y <c>receipt_other_holder</c> (Valle) de la vigencia y,
///   si no trae ninguno, por sus procesos fiscales (<see cref="OrigenProcesosFiscales"/>): una sola por vigencia.</item>
///   <item>Cambio de propietario: el documento difiere del de la ejecución anterior que lo tenía, o hay <c>receipt_other_holder</c>.</item>
/// </list>
/// </summary>
/// <example>
/// <code>
/// var senales = SenalesPlaca.Evaluar(ejecuciones, new DateOnly(2026, 12, 10), ventanaDias: 15);
/// senales[^1].De(2025); // [VENCIDA]
/// </code>
/// </example>
public static class SenalesPlaca
{
    public const string AvisoNoLiquidable = "period_not_liquidable";
    public const string AvisoOtroTitular = "receipt_other_holder";

    public const string TextoVencida = "Vencida";
    public const string TextoReciboPorVencer = "Recibo por vencer";
    public const string TextoSinFechaLimite = "El portal no informa fecha límite";
    public const string TextoDeudaCambio = "La deuda cambió";
    public const string TextoIndeterminada = "Indeterminada: prescripción probable";
    public const string TextoCoactivo = "Deuda sin cuantificar — posible cobro coactivo, bloqueo o acuerdo de pago";
    public const string TextoCoactivoOtroPropietario = "Cobro coactivo a nombre de un propietario anterior";
    public const string TextoProcesoFiscal = "Proceso fiscal o de cobro coactivo";

    /// <summary>Origen de COACTIVO_O_EMBARGO por <c>pendingPeriods[].fiscalProcesses</c> (CONTRATO §4.2.1).</summary>
    public const string OrigenProcesosFiscales = "fiscal_processes";

    /// <summary>Años tras los que una vigencia que desaparece se presume prescrita (D18).</summary>
    public const int AniosPrescripcion = 5;

    public static IReadOnlyList<SenalesEjecucion> Evaluar(IReadOnlyList<EjecucionParaSenales> cronologicas, DateOnly hoy, int ventanaDias)
    {
        ArgumentNullException.ThrowIfNull(cronologicas);
        var ultimaExitosa = -1;
        for (var i = 0; i < cronologicas.Count; i++)
        {
            if (cronologicas[i].Exitosa)
                ultimaExitosa = i;
        }

        var resultado = new List<SenalesEjecucion>(cronologicas.Count);
        for (var i = 0; i < cronologicas.Count; i++)
        {
            var e = cronologicas[i];
            var porVigencia = new Dictionary<int, IReadOnlyList<SenalVigencia>>();
            foreach (var v in e.Vigencias)
            {
                var senales = new List<SenalVigencia>();
                if (v.FechaLimite is not { } limite)
                    senales.Add(new SenalVigencia(TipoSenalVigencia.SinFechaLimite, TextoSinFechaLimite));
                else if (i == ultimaExitosa)
                {
                    var dias = limite.DayNumber - hoy.DayNumber;
                    if (dias < 0)
                        senales.Add(new SenalVigencia(TipoSenalVigencia.Vencida, TextoVencida));
                    else if (dias <= ventanaDias)
                        senales.Add(new SenalVigencia(TipoSenalVigencia.ReciboPorVencer, TextoReciboPorVencer, dias));
                }

                if (e.Exitosa && AnteriorConVigencia(cronologicas, i, v.Periodo) is { } previa
                    && previa.Total is { } antes && v.Total is { } ahora && antes != ahora)
                    senales.Add(new SenalVigencia(TipoSenalVigencia.DeudaCambio, TextoDeudaCambio));

                if (e.Exitosa && SiguienteExitosa(cronologicas, i) is { } siguiente
                    && string.Equals(siguiente.ResultadoStatus, "con_deuda", StringComparison.Ordinal)
                    && siguiente.Vigencias.All(s => s.Periodo != v.Periodo)
                    && v.Periodo < (siguiente.AnioConsulta ?? hoy.Year) - AniosPrescripcion)
                    senales.Add(new SenalVigencia(TipoSenalVigencia.Indeterminada, TextoIndeterminada));

                if (e.Avisos.Any(a => a.Periodo == v.Periodo && string.Equals(a.Codigo, AvisoNoLiquidable, StringComparison.Ordinal)))
                    senales.Add(new SenalVigencia(TipoSenalVigencia.CoactivoOEmbargo, TextoCoactivo));
                else if (e.Avisos.Any(a => a.Periodo == v.Periodo && string.Equals(a.Codigo, AvisoOtroTitular, StringComparison.Ordinal)))
                    senales.Add(new SenalVigencia(TipoSenalVigencia.CoactivoOEmbargo, TextoCoactivoOtroPropietario));
                else if (v.ConProcesoFiscal)
                    senales.Add(new SenalVigencia(TipoSenalVigencia.CoactivoOEmbargo, TextoProcesoFiscal));

                porVigencia[v.Periodo] = senales;
            }

            resultado.Add(new SenalesEjecucion(porVigencia, CambioPropietario(cronologicas, i)));
        }

        return resultado;
    }

    private static VigenciaParaSenales? AnteriorConVigencia(IReadOnlyList<EjecucionParaSenales> e, int i, int periodo)
    {
        for (var j = i - 1; j >= 0; j--)
        {
            if (e[j].Exitosa && e[j].Vigencias.FirstOrDefault(v => v.Periodo == periodo) is { } previa)
                return previa;
        }

        return null;
    }

    private static EjecucionParaSenales? SiguienteExitosa(IReadOnlyList<EjecucionParaSenales> e, int i)
    {
        for (var k = i + 1; k < e.Count; k++)
        {
            if (e[k].Exitosa)
                return e[k];
        }

        return null;
    }

    private static bool CambioPropietario(IReadOnlyList<EjecucionParaSenales> e, int i)
    {
        if (e[i].Avisos.Any(a => string.Equals(a.Codigo, AvisoOtroTitular, StringComparison.Ordinal)))
            return true;
        if (e[i].Propietario is not { } actual)
            return false;
        for (var j = i - 1; j >= 0; j--)
        {
            if (e[j].Propietario is { } anterior)
                return !string.Equals(anterior, actual, StringComparison.Ordinal);
        }

        return false;
    }
}
