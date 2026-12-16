namespace Flit.Comparendos.Domain.Operacion;

/// <summary>
/// Frente 4: la única acción operativa que se sugiere para un comparendo, en orden de prioridad (gana la primera que
/// aplica). Nunca es consejo legal: no recomienda generar un DP ni una tipología (eso sigue en la sección DP).
/// </summary>
public enum SiguientePaso
{
    /// <summary>1. Pagado o inactivo: no hay nada que hacer.</summary>
    SinAccionesCerrado = 1,
    /// <summary>2. Hay un correo del organismo asociado al DP que se puede confirmar.</summary>
    RevisarRespuestaCorreo = 2,
    /// <summary>3. El DP no se pudo enviar (EnvioFallido).</summary>
    ReintentarEnvioDp = 3,
    /// <summary>4. DP favorable por confirmar.</summary>
    ConfirmarFavorable = 4,
    /// <summary>5. El organismo rechazó el cambio de contraventor.</summary>
    RevisarRechazoCambio = 5,
    /// <summary>6. Últimos días del 50 % y sin conductor.</summary>
    AsignarConductorDescuento = 6,
    /// <summary>7. Últimos días del 50 %, con conductor y sin solicitud de cambio.</summary>
    SolicitarCambioDescuento = 7,
    /// <summary>8. Activo y sin conductor.</summary>
    AsignarConductor = 8,
    /// <summary>9. Conductor con correo y sin aviso enviado.</summary>
    EnviarAviso = 9,
    /// <summary>10. DP enviado y vencido el plazo de respuesta del organismo.</summary>
    OrganismoSinResponder = 10,
    /// <summary>11. En cobro coactivo.</summary>
    CobroCoactivo = 11,
    /// <summary>12. Nada de lo anterior.</summary>
    SinPendientes = 12,
}

/// <summary>Sección del detalle a la que lleva el botón; <see cref="Ninguna"/> = solo texto.</summary>
public enum SeccionPaso
{
    Ninguna = 0,
    Dp = 1,
    Contraventor = 2,
    Pago = 3,
    /// <summary>La acción vive en la cabecera (enviar aviso).</summary>
    Aviso = 4,
}

/// <summary>Tono de la tarjeta: urgente (rojo), pronto (amarillo), revisar (azul), al día (verde).</summary>
public enum UrgenciaPaso
{
    AlDia = 0,
    Revisar = 1,
    Pronto = 2,
    Urgente = 3,
}

/// <summary>
/// La acción sugerida ya resuelta, con su texto de negocio. <see cref="Dias"/> solo en los pasos del 50 % (días hábiles
/// que quedan); <see cref="Fecha"/> solo en <see cref="SiguientePaso.SinAccionesCerrado"/> con pago (fecha del pago).
/// El permiso del botón lo decide la pantalla con la sesión; aquí no se filtra por usuario. <see cref="Ademas"/> es el
/// aviso de plazo vencido cuando otra acción tiene más prioridad (Epic #15109): se muestra junto al paso, no lo reemplaza.
/// </summary>
public sealed record PasoSugerido(
    SiguientePaso Codigo,
    string Texto,
    SeccionPaso Seccion,
    UrgenciaPaso Urgencia,
    int? Dias = null,
    DateOnly? Fecha = null,
    string? Ademas = null);
