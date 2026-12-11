using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Domain.Libro;

namespace Flit.Impuestos.Api.Modulos.Libro;

/// <summary>
/// Una vigencia observada en <c>pendingPeriods</c>; todo monto puede ser null («sin dato», nunca 0). <see cref="ConProcesoFiscal"/>:
/// la vigencia trae <c>fiscalProcesses</c> no vacío (CONTRATO §4.2.1), liquidada o no.
/// </summary>
public sealed record VigenciaObservada(
    int Vigencia, decimal? Avaluo, decimal? Impuesto, decimal? Sancion, decimal? Intereses, decimal? Descuento, decimal? Total,
    DateOnly? Vencimiento, bool NoLiquidable, bool ConProcesoFiscal = false);

/// <summary><c>lastPayment</c> del portal.</summary>
public sealed record UltimoPagoObservado(int Vigencia, DateOnly? Fecha, decimal? Monto);

/// <summary>
/// Una ejecución de la placa vista por el libro mayor: instante <c>t</c> (<c>consultedAt</c> o el fin del intento), estado técnico
/// (<c>succeeded</c>, <c>partial</c>, <c>failed</c>) y de negocio, departamento, vigencias y <c>lastPayment</c>.
/// </summary>
public sealed record ObservacionLibro(
    Guid TenantId, Guid PlacaCompaniaId, Guid IntentoId, int Attempt, DateTimeOffset Instante, string ConsultaStatus, string? ResultadoStatus,
    string? Motivo, string? Departamento, IReadOnlyList<VigenciaObservada> Vigencias, UltimoPagoObservado? UltimoPago)
{
    /// <summary>Solo <c>succeeded</c> y <c>partial</c> tocan obligaciones; un <c>failed</c> no (CONTRATO §9.2).</summary>
    public bool Proyectable => ConsultaStatus is "succeeded" or "partial"
        && ResultadoStatus is Resultados.ConDeuda or Resultados.PazYSalvo or Resultados.SinObligacion;

    public static class Resultados
    {
        public const string ConDeuda = "con_deuda";
        public const string PazYSalvo = "paz_y_salvo";
        public const string SinObligacion = "sin_obligacion";
    }
}

/// <summary>
/// Conciliación de obligaciones por vigencia (HU #14959 E2; plan D.3, D1, D18 y CONTRATO §9.2). Sin I/O: recibe las obligaciones de
/// la placa y una ejecución, cambia las existentes y devuelve las nuevas.
/// <list type="number">
///   <item>Vigencia con montos: crea ABIERTA con la foto inicial congelada (<c>total_inicial = totalToPay</c>, que ya incluye
///   <c>otherCharges</c>), actualiza la última observación con deuda o reabre una cerrada con rastro.</item>
///   <item>Vigencia con <c>period_not_liquidable</c>: NO_LIQUIDABLE mientras siga así; no suma como 0.</item>
///   <item><c>con_proceso_fiscal</c>: si la última observación de la vigencia trae <c>fiscalProcesses</c> (CONTRATO §4.2.1), liquidada
///   o no; se enciende y se apaga con cada observación.</item>
///   <item>ABIERTA o NO_LIQUIDABLE que no viene: <c>paz_y_salvo</c> ⇒ PAGADA; <c>con_deuda</c> ⇒ PAGADA (DESAPARECE_CON_DEUDA),
///   salvo vigencia de más de 5 años (INDETERMINADA, PRESCRIPCION_PROBABLE) o cambio de departamento (INDETERMINADA, TRASLADO);
///   <c>sin_obligacion</c> ⇒ SIN_OBLIGACION, nunca PAGADA.</item>
///   <item>Valor pagado: registrado a mano &gt; <c>lastPayment</c> de la vigencia (PORTAL) &gt; inferido (<c>total_ultimo</c>, fecha
///   entre la última observación con deuda y la detección del cierre). <c>lastPayment</c> posterior también paga una INDETERMINADA
///   y mejora una inferida.</item>
/// </list>
/// </summary>
/// <example>
/// <code>
/// foreach (var nueva in ConciliadorObligaciones.Conciliar(obligaciones, observacion)) db.Add(nueva);
/// </code>
/// </example>
public static class ConciliadorObligaciones
{
    /// <summary>Años hacia atrás después de los cuales una vigencia que desaparece es «prescripción probable» (D18).</summary>
    public const int AniosPrescripcion = 5;

    public static IReadOnlyList<ObligacionFiscal> Conciliar(IList<ObligacionFiscal> obligaciones, ObservacionLibro obs)
    {
        ArgumentNullException.ThrowIfNull(obligaciones);
        ArgumentNullException.ThrowIfNull(obs);
        var nuevas = new List<ObligacionFiscal>();
        if (!obs.Proyectable)
            return nuevas;

        var t = obs.Instante;
        var vistas = new HashSet<int>();
        foreach (var v in obs.Vigencias)
        {
            vistas.Add(v.Vigencia);
            var o = obligaciones.FirstOrDefault(x => x.Vigencia == v.Vigencia);
            if (o is null)
            {
                o = new ObligacionFiscal
                {
                    TenantId = obs.TenantId,
                    PlacaCompaniaId = obs.PlacaCompaniaId,
                    Vigencia = v.Vigencia,
                    DepartamentoCodigo = obs.Departamento,
                    PrimerIntentoId = obs.IntentoId,
                    PrimeraObservacion = t,
                    ImpuestoInicial = v.NoLiquidable ? null : v.Impuesto,
                    ImpuestoPleno = v.NoLiquidable ? null : v.Impuesto,
                    DescuentoInicial = v.NoLiquidable ? null : v.Descuento,
                    TotalInicial = v.NoLiquidable ? null : v.Total,
                    Avaluo = v.Avaluo,
                };
                nuevas.Add(o);
                obligaciones.Add(o);
            }
            else if (o.Estado is not (EstadosObligacion.Abierta or EstadosObligacion.NoLiquidable))
            {
                Reabrir(o, t);
            }

            if (o.TotalInicial is null && !v.NoLiquidable && o.Estado == EstadosObligacion.NoLiquidable)
            {
                // La foto inicial se congela en la primera ejecución que trae la vigencia con montos.
                o.ImpuestoInicial = v.Impuesto;
                o.DescuentoInicial = v.Descuento;
                o.TotalInicial = v.Total;
            }

            o.Estado = v.NoLiquidable ? EstadosObligacion.NoLiquidable : EstadosObligacion.Abierta;
            o.ConProcesoFiscal = v.ConProcesoFiscal;
            o.UltimoIntentoDeudaId = obs.IntentoId;
            o.UltimaObservacionDeuda = t;
            if (!v.NoLiquidable)
            {
                o.TotalUltimo = v.Total;
                o.DescuentoUltimo = v.Descuento;
                o.SancionUltima = v.Sancion;
                o.InteresesUltimos = v.Intereses;
                o.VencimientoRecibo = v.Vencimiento;
                o.Avaluo = v.Avaluo ?? o.Avaluo;
                o.ImpuestoPleno = v.Impuesto ?? o.ImpuestoPleno;
            }

            o.ActualizadoEn = t;
        }

        foreach (var o in obligaciones.Where(o => !vistas.Contains(o.Vigencia)))
        {
            if (o.Estado is EstadosObligacion.Abierta or EstadosObligacion.NoLiquidable)
                Cerrar(o, obs);
            else if (obs.UltimoPago is { } pago && pago.Vigencia == o.Vigencia
                && (o.Estado == EstadosObligacion.Indeterminada || (o.Estado == EstadosObligacion.Pagada && o.PagoFuente == FuentesPago.Inferido)))
            {
                o.Estado = EstadosObligacion.Pagada;
                if (o.CierreRegla == ReglasCierre.PrescripcionProbable || o.CierreRegla == ReglasCierre.Traslado)
                    o.CierreRegla = ReglasCierre.PagoPortal;
                PagoPortal(o, pago);
                o.ActualizadoEn = obs.Instante;
            }
        }

        return nuevas;
    }

    private static void Cerrar(ObligacionFiscal o, ObservacionLibro obs)
    {
        o.CierreIntentoId = obs.IntentoId;
        o.CierreDetectadoEn = obs.Instante;
        o.ActualizadoEn = obs.Instante;
        switch (obs.ResultadoStatus)
        {
            case ObservacionLibro.Resultados.SinObligacion:
                o.Estado = EstadosObligacion.SinObligacion;
                o.CierreRegla = ReglasCierre.SinObligacion;
                o.EstadoMotivo = obs.Motivo is { Length: > 32 } m ? m[..32] : obs.Motivo;
                return;
            case ObservacionLibro.Resultados.ConDeuda when o.Vigencia < AnioBogota(obs.Instante) - AniosPrescripcion:
                Indeterminada(o, ReglasCierre.PrescripcionProbable, obs);
                return;
            case ObservacionLibro.Resultados.ConDeuda when o.DepartamentoCodigo is { } antes && obs.Departamento is { } ahora
                && !string.Equals(antes, ahora, StringComparison.Ordinal):
                Indeterminada(o, ReglasCierre.Traslado, obs);
                return;
        }

        o.Estado = EstadosObligacion.Pagada;
        o.CierreRegla = obs.ResultadoStatus == ObservacionLibro.Resultados.PazYSalvo ? ReglasCierre.PazYSalvo : ReglasCierre.DesapareceConDeuda;
        if (FuentesPago.EsRegistrada(o.PagoFuente))
            return;
        if (obs.UltimoPago is { } pago && pago.Vigencia == o.Vigencia)
        {
            PagoPortal(o, pago);
            return;
        }

        o.ValorPagado = o.TotalUltimo;
        o.FechaPago = DateOnly.FromDateTime(obs.Instante.ToOffset(TimeSpan.FromHours(-5)).DateTime);
        o.PagoFuente = FuentesPago.Inferido;
    }

    private static void Indeterminada(ObligacionFiscal o, string regla, ObservacionLibro obs)
    {
        o.Estado = EstadosObligacion.Indeterminada;
        o.CierreRegla = regla;
        o.ValorPagado = null;
        o.FechaPago = null;
        o.PagoFuente = null;
        if (obs.UltimoPago is { } pago && pago.Vigencia == o.Vigencia)
        {
            o.Estado = EstadosObligacion.Pagada;
            o.CierreRegla = ReglasCierre.PagoPortal;
            PagoPortal(o, pago);
        }
    }

    private static void PagoPortal(ObligacionFiscal o, UltimoPagoObservado pago)
    {
        o.ValorPagado = pago.Monto;
        o.FechaPago = pago.Fecha;
        o.PagoFuente = FuentesPago.Portal;
    }

    /// <summary>Año calendario en America/Bogota (UTC−5, sin horario de verano): el borde del 31 de diciembre (C21).</summary>
    public static int AnioBogota(DateTimeOffset instante) => instante.ToOffset(TimeSpan.FromHours(-5)).Year;

    private static void Reabrir(ObligacionFiscal o, DateTimeOffset t)
    {
        o.ReabiertaEn = t;
        o.ReabiertaVeces++;
        o.CierreIntentoId = null;
        o.CierreDetectadoEn = null;
        o.CierreRegla = null;
        o.EstadoMotivo = null;
        // Un pago registrado a mano o importado no se borra al reabrir (C10): reabrir solo afecta lo inferido o informado.
        if (FuentesPago.EsRegistrada(o.PagoFuente))
            return;
        o.ValorPagado = null;
        o.FechaPago = null;
        o.PagoFuente = null;
    }
}
