using Flit.Flotas.Api.Modulos.Flota;

namespace Flit.Flotas.Api.Modulos.Verificacion;

/// <summary>
/// Política de cadencia inteligente de consultas por frente (Oleada 1 — Plan Maestro):
/// evita reconsultas innecesarias en RUNT, Impuestos (anual cuando está al día) y RTM (cuando aún no aplica por norma).
/// </summary>
public static class PoliticaFrecuenciaConsultas
{
    public const int VentanaHorasRuntPorDefecto = 24;
    public const int AnticipacionDiasPrimeraRtm = 30;

    /// <summary>
    /// Decide si conviene consultar el RUNT para un vehículo: siempre si nunca se ha verificado, si tiene algún documento
    /// vencido o por vencer (≤ 30 días), o si venció la ventana de frescura configurada.
    /// </summary>
    public static bool DebeConsultarRunt(
        DateTimeOffset? ultimaConsulta,
        DateOnly? soatVence,
        DateOnly? rtmVence,
        DateOnly hoy,
        DateTimeOffset ahora,
        int ventanaHoras = VentanaHorasRuntPorDefecto,
        bool forzar = false)
    {
        if (forzar || ultimaConsulta is null)
            return true;
        if (Vencimientos.AlgunoVencido(soatVence, rtmVence, hoy) || Vencimientos.AlgunoPorVencer(soatVence, rtmVence, hoy))
            return true;
        return ahora - ultimaConsulta.Value >= TimeSpan.FromHours(Math.Max(ventanaHoras, 1));
    }

    /// <summary>
    /// Impuestos: si la vigencia del año calendario en curso ya figura pagada / AL_DIA, no vuelve a consultar hasta el
    /// siguiente año fiscal, salvo que se solicite reconfirmación manual.
    /// </summary>
    public static bool DebeConsultarImpuesto(int? anioPagadoConfirmado, DateOnly hoy, bool forzar = false) =>
        forzar || anioPagadoConfirmado is null || anioPagadoConfirmado.Value < hoy.Year;

    /// <summary>
    /// RTM: omite consulta dedicada si el vehículo está exento por primera revisión normativa (Ley 2294) hasta 30 días
    /// antes de la fecha en que empieza a aplicar.
    /// </summary>
    public static bool DebeConsultarRtm(DateOnly? rtmVence, DateOnly? fechaMatricula, string? tipoServicio, string? claseVehiculo, DateOnly hoy)
    {
        if (rtmVence is not null)
            return true;
        var aplicaDesde = Vencimientos.RtmAplicaDesde(fechaMatricula, tipoServicio, claseVehiculo);
        return aplicaDesde is null || hoy >= aplicaDesde.Value.AddDays(-AnticipacionDiasPrimeraRtm);
    }
}
