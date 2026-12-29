using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Plazos;

namespace Flit.Comparendos.Domain.Operacion;

/// <summary>
/// Frente 4: lo que el calculador necesita saber de un comparendo, ya resuelto por quien lo llama (detalle o bandeja).
/// Son hechos del sistema, sin consulta a la base: así el cálculo se prueba solo y detalle y bandeja nunca discrepan.
/// </summary>
/// <param name="Activo">El comparendo sigue activo (no desapareció de la fuente ni lo inactivó un usuario).</param>
/// <param name="Pagado">Está pagado.</param>
/// <param name="FechaPago">Fecha del pago, si se conoce (solo se usa en el texto de «pagado el …»).</param>
/// <param name="EnCobroCoactivo">Está en cobro coactivo.</param>
/// <param name="Situacion">La situación legal de hoy, del <c>MotorDePlazos</c>.</param>
/// <param name="TieneConductor">Hay un contraventor asignado.</param>
/// <param name="ConductorConCorreo">El contraventor tiene correo.</param>
/// <param name="NotificadoFisicamente">Ya se notificó al conductor en físico.</param>
/// <param name="EstadoNotificacion">Último aviso escalonado enviado; <c>SinNotificar</c> = ninguno.</param>
/// <param name="EstadoCambio">Estado del cambio de contraventor ante el organismo.</param>
/// <param name="Dp">El derecho de petición del comparendo, si hay.</param>
/// <param name="CorreoConfirmable">Hay un correo del organismo asociado a este DP que se puede confirmar.</param>
public sealed record HechosSiguientePaso(
    bool Activo,
    bool Pagado,
    DateOnly? FechaPago,
    bool EnCobroCoactivo,
    SituacionLegal Situacion,
    bool TieneConductor,
    bool ConductorConCorreo,
    bool NotificadoFisicamente,
    EstadoNotificacionConductor EstadoNotificacion,
    EstadoCambioContraventor EstadoCambio,
    HechosDp? Dp,
    bool CorreoConfirmable);

/// <summary>Del DP, solo lo que decide el siguiente paso.</summary>
/// <param name="Estado">Estado del envío.</param>
/// <param name="RespuestaSentido">Sentido de la respuesta registrada, si hay.</param>
/// <param name="AdmiteRespuesta">El DP admite que se registre una respuesta (enviado, o con respuesta automática por reemplazar).</param>
/// <param name="FechaLimiteRespuestaOt">Fecha límite de respuesta del organismo.</param>
public sealed record HechosDp(
    EstadoDp Estado,
    SentidoRespuestaOt? RespuestaSentido,
    bool AdmiteRespuesta,
    DateOnly? FechaLimiteRespuestaOt);

/// <summary>
/// Frente 4: la única acción operativa sugerida para un comparendo. Función pura: gana la primera de las 12 reglas que
/// aplica (<see cref="SiguientePaso"/>, en orden de prioridad). Nada de consejo legal: no recomienda generar un DP, ni
/// una tipología, ni evaluar un pago. Los textos son de negocio (sin proveedores ni nombres de enums).
/// </summary>
public static class CalculadorSiguientePaso
{
    /// <summary>Hasta cuántos días hábiles del 50 % se considera «últimos días».</summary>
    public const int DiasUltimosDelCincuenta = 3;

    private static readonly string[] Meses = ["ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sep", "oct", "nov", "dic"];

    /// <summary>El aviso del DP enviado, sin respuesta y con el plazo del organismo vencido.</summary>
    public const string TextoOrganismoSinResponder = "El organismo no ha respondido en el plazo";

    /// <summary>DP 2.0: sí contestó, pero sin resolver lo pedido.</summary>
    public const string TextoOrganismoSinResolver = "El organismo no ha resuelto de fondo en el plazo";

    /// <summary>
    /// DP 2.0: el organismo lo tiene y todavía debe una respuesta de fondo. Es la regla de «espera respuesta» en toda la aplicación; en las
    /// consultas a la base va escrita igual.
    /// </summary>
    public static bool EsperaRespuesta(EstadoDp estado, SentidoRespuestaOt? sentido) =>
        estado == EstadoDp.Enviado && sentido is null or SentidoRespuestaOt.SinFondo;

    public static PasoSugerido Calcular(HechosSiguientePaso h, DateOnly hoy)
    {
        ArgumentNullException.ThrowIfNull(h);
        ArgumentNullException.ThrowIfNull(h.Situacion);
        var paso = Principal(h, hoy);
        // Epic #15109: el plazo vencido se sigue viendo aunque gane otra acción. No aplica si ya está cerrado, si es el
        // propio paso, o si hay un correo del organismo por revisar (ahí sí respondió).
        return SinResponder(h.Dp, hoy) && paso.Codigo is not (SiguientePaso.SinAccionesCerrado or SiguientePaso.RevisarRespuestaCorreo or SiguientePaso.OrganismoSinResponder)
            ? paso with { Ademas = TextoPlazoVencido(h.Dp) }
            : paso;
    }

    private static bool SinResponder(HechosDp? dp, DateOnly hoy) =>
        dp is { FechaLimiteRespuestaOt: { } limite } && EsperaRespuesta(dp.Estado, dp.RespuestaSentido) && hoy > limite;

    private static string TextoPlazoVencido(HechosDp? dp) => dp?.RespuestaSentido is null ? TextoOrganismoSinResponder : TextoOrganismoSinResolver;

    private static PasoSugerido Principal(HechosSiguientePaso h, DateOnly hoy)
    {

        // 1. Cerrado.
        if (h.Pagado)
            return new(SiguientePaso.SinAccionesCerrado, h.FechaPago is { } f ? $"Sin acciones: pagado el {Fecha(f)}" : "Sin acciones: pagado",
                SeccionPaso.Ninguna, UrgenciaPaso.AlDia, Fecha: h.FechaPago);
        if (!h.Activo)
            return new(SiguientePaso.SinAccionesCerrado, "Sin acciones: inactivo", SeccionPaso.Ninguna, UrgenciaPaso.AlDia);

        var dp = h.Dp;

        // 2. Respuesta del organismo por correo, lista para confirmar.
        if (h.CorreoConfirmable && dp is { AdmiteRespuesta: true })
            return new(SiguientePaso.RevisarRespuestaCorreo, "El organismo respondió por correo: revise y confirme", SeccionPaso.Dp, UrgenciaPaso.Revisar);

        // 3. El DP no salió.
        if (dp is { Estado: EstadoDp.EnvioFallido })
            return new(SiguientePaso.ReintentarEnvioDp, "El DP no se pudo enviar: reintente el envío", SeccionPaso.Dp, UrgenciaPaso.Urgente);

        // 4. Favorable que la fuente ya no muestra.
        if (dp is { RespuestaSentido: SentidoRespuestaOt.FavorablePorConfirmar })
            return new(SiguientePaso.ConfirmarFavorable, "Ya no figura en la fuente: confirme el resultado", SeccionPaso.Dp, UrgenciaPaso.Revisar);

        // 5. El organismo rechazó el cambio.
        if (h.EstadoCambio == EstadoCambioContraventor.RechazadoOt)
            return new(SiguientePaso.RevisarRechazoCambio, "El organismo rechazó el cambio de contraventor", SeccionPaso.Contraventor, UrgenciaPaso.Pronto);

        // 6 y 7. Últimos días del 50 %.
        if (h.Situacion is { DescuentoVigente: Descuento.Cincuenta, HabilesRestantesDescuento: { } n } && n <= DiasUltimosDelCincuenta)
        {
            if (!h.TieneConductor)
                return new(SiguientePaso.AsignarConductorDescuento, $"{PlazoDel50(n)}: asigne el conductor", SeccionPaso.Contraventor, UrgenciaPaso.Pronto, Dias: n);
            if (h.EstadoCambio == EstadoCambioContraventor.SinSolicitar)
                return new(SiguientePaso.SolicitarCambioDescuento, $"{PlazoDel50(n)}: solicite el cambio de contraventor", SeccionPaso.Contraventor, UrgenciaPaso.Pronto, Dias: n);
        }

        // 8. Sin conductor.
        if (!h.TieneConductor)
            return new(SiguientePaso.AsignarConductor, "Falta el conductor responsable", SeccionPaso.Contraventor, UrgenciaPaso.Revisar);

        // 9. Conductor sin avisar.
        if (h.ConductorConCorreo && !h.NotificadoFisicamente && h.EstadoNotificacion == EstadoNotificacionConductor.SinNotificar)
            return new(SiguientePaso.EnviarAviso, "Avise al conductor", SeccionPaso.Aviso, UrgenciaPaso.Revisar);

        // 10. El organismo no contestó a tiempo.
        if (SinResponder(dp, hoy))
            return new(SiguientePaso.OrganismoSinResponder, TextoPlazoVencido(dp), SeccionPaso.Dp, UrgenciaPaso.Revisar);

        // 11. Cobro coactivo.
        if (h.EnCobroCoactivo)
            return new(SiguientePaso.CobroCoactivo, "Está en cobro coactivo", SeccionPaso.Pago, UrgenciaPaso.Pronto);

        // 12. Nada pendiente.
        return new(SiguientePaso.SinPendientes, "Sin acciones pendientes", SeccionPaso.Ninguna, UrgenciaPaso.AlDia);
    }

    /// <summary>«Quedan 2 días del 50 %», «Queda 1 día del 50 %» y, el último día, «Hoy es el último día del 50 %».</summary>
    private static string PlazoDel50(int dias) => dias switch
    {
        0 => "Hoy es el último día del 50 %",
        1 => "Queda 1 día del 50 %",
        _ => $"Quedan {dias} días del 50 %",
    };

    /// <summary>«15 dic»: a mano, porque el servicio corre con globalización invariante (es-CO lanza).</summary>
    private static string Fecha(DateOnly d) => $"{d.Day} {Meses[d.Month - 1]}";
}
