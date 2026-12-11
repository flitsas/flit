namespace Flit.Impuestos.Domain.Liquidaciones;

/// <summary>Cómo terminó la última liquidación del día de una placa en la compañía (regla del mismo día, D10.2).</summary>
public enum UltimaDelDia
{
    Ninguna,
    EnCurso,
    PazYSalvo,
    SinObligacion,
    ConDeuda,
    Fallida,
}

/// <summary>
/// Regla del mismo día en Impuestos (HU #14959 B4; D10.2 = D10.1 de Diagnóstico): la carga automática omite la placa solo si la
/// ÚLTIMA liquidación del día (America/Bogota) de esa placa en la compañía quedó en paz y salvo, sin obligación o sigue en curso.
/// Con deuda o en error se vuelve a liquidar, así un pago hecho hoy se verifica hoy. «Liquidar ahora», «Verificar pago», el
/// express y el reproceso son manuales y nunca se omiten. Una ejecución omitida no es una liquidación.
/// </summary>
/// <example>
/// <code>
/// ReglaMismoDia.MotivoOmision(manual: false, ReglaMismoDia.Clasificar(EstadoItem.Exitoso, "paz_y_salvo")); // MensajePazYSalvo
/// </code>
/// </example>
public static class ReglaMismoDia
{
    public const string MensajeEnCurso = "Omitida: ya hay una liquidación en curso de esta placa hoy";
    public const string MensajePazYSalvo = "Omitida: esta placa ya quedó en paz y salvo hoy";
    public const string MensajeSinObligacion = "Omitida: esta placa ya se consultó hoy y no tiene obligación en el departamento";

    /// <summary>Estados en vuelo: la liquidación sigue en curso.</summary>
    public static bool EnCurso(EstadoItem estado) => estado is EstadoItem.Pendiente or EstadoItem.ConsultandoRunt
        or EstadoItem.ReintentoProgramado or EstadoItem.Enviando or EstadoItem.Enviado or EstadoItem.Incierto;

    /// <summary>Clasifica una ejecución por su estado y su <c>result.status</c>; <c>OMITIDA</c> no se clasifica (no es liquidación).</summary>
    public static UltimaDelDia Clasificar(EstadoItem estado, string? resultadoStatus)
    {
        if (EnCurso(estado))
            return UltimaDelDia.EnCurso;
        if (estado != EstadoItem.Exitoso)
            return UltimaDelDia.Fallida;
        return resultadoStatus switch
        {
            "paz_y_salvo" => UltimaDelDia.PazYSalvo,
            "sin_obligacion" => UltimaDelDia.SinObligacion,
            _ => UltimaDelDia.ConDeuda,
        };
    }

    /// <summary>El literal de la omisión, o null si esta carga debe consultar RUNT e impuesto.</summary>
    public static string? MotivoOmision(bool manual, UltimaDelDia ultima) => manual ? null : ultima switch
    {
        UltimaDelDia.EnCurso => MensajeEnCurso,
        UltimaDelDia.PazYSalvo => MensajePazYSalvo,
        UltimaDelDia.SinObligacion => MensajeSinObligacion,
        _ => null,
    };
}

/// <summary>Capa del fallo de una ejecución: el RUNT o el scraper de impuesto.</summary>
public enum CapaFallo
{
    Runt,
    Impuesto,
}
