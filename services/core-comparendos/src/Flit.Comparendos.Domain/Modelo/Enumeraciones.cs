namespace Flit.Comparendos.Domain.Modelo;

// Enumeraciones del modelo (especificación GDC §3.1). Se guardan como texto con su nombre (o smallint en
// TipoIngreso, por compatibilidad con V1), así que renombrar un valor exige migración de datos.

/// <summary>Por dónde entró el comparendo; nunca cambia. Valores de V1 y ADO #12878.</summary>
public enum TipoIngreso : short
{
    SimitNit = 0,
    ManualV1 = 1,
    Ocr = 2,
    OcrComplemento = 3,
    MunicipalNit = 4,
    SimitPlaca = 5,
    MunicipalPlaca = 6,
}

/// <summary>Canal automático: fuente + forma de consulta.</summary>
public enum CanalIngesta
{
    SimitNit,
    SimitPlaca,
    MunicipalNit,
    MunicipalPlaca,
}

/// <summary>Frente 7: lista del paquete SIMIT de donde salió el comparendo (solo fuentes que distinguen listas).</summary>
public enum ListaSimit
{
    Comparendos,
    Multas,
    Resoluciones,
}

/// <summary>
/// Frente 7: etapa del comparendo en SIMIT. «Multa» solo con prueba de resolución (número de resolución, de la consulta SIMIT o
/// de la de resoluciones); «CobroCoactivo» cuando la fuente lo dice. Nunca se deduce por fechas ni por la lista de origen.
/// </summary>
public enum EtapaSimit
{
    Comparendo,
    Multa,
    CobroCoactivo,
}

/// <summary>Filtro «Fuente» de la bandeja.</summary>
public enum Fuente
{
    Simit,
    Municipal,
    Ocr,
    MigracionV1,
}

/// <summary>Tipos de documento con su código SmartCloud (CC=1 … CV=9; el 5 no existe) [ADO #13029].</summary>
public enum TipoDocumento
{
    CC = 1,
    TI = 2,
    CE = 3,
    NIT = 4,
    PA = 6,
    CD = 7,
    RC = 8,
    CV = 9,
}

public enum MotivoInactivacion
{
    DesaparecidoFuente,
    InactivadoOperador,
}

/// <summary>Gestión jurídica del comparendo (C17: se guarda esto y el estado legal se calcula).</summary>
public enum EstadoGestion
{
    SinGestion,
    DpEnviado,
    RespuestaOt,
}

/// <summary>Último aviso escalonado enviado al conductor.</summary>
public enum EstadoNotificacionConductor
{
    SinNotificar,
    Aviso1,
    Aviso2,
    Aviso3,
}

public enum EstadoCambioContraventor
{
    NoAplica,
    SinSolicitar,
    Solicitado,
    RechazadoOt,
    AceptadoOt,
}

public enum EstadoConsultaContraventor
{
    NoAplica,
    Pendiente,
    Encontrado,
    NoEncontrado,

    /// <summary>Fallo temporal: se reintenta (un intento por día, hasta 3 en total).</summary>
    Error,

    /// <summary>GDC «sin hora»: sin hora en el comparendo y el contrato cambió ese día. No se asigna: lo revisa la gestora.</summary>
    SinHora,

    /// <summary>GDC punto 20: fallo definitivo tras 3 intentos. Ni el trabajo ni la consulta manual lo vuelven a intentar.</summary>
    Agotada,
}

public enum OrigenContraventor
{
    Api,
    Manual,
    MigracionV1,
}

public enum EstadoDp
{
    Enviando,

    /// <summary>DP 2.0: su carta está lista y falta que una persona la radique en el portal. El organismo todavía no la tiene.</summary>
    PorRadicar,
    Enviado,
    EnvioFallido,
    Respondido,
}

public enum SentidoRespuestaOt
{
    Favorable,
    Desfavorable,

    /// <summary>Frente 2: el comparendo dejó de aparecer con el DP enviado. No cuenta como éxito ni como ahorro hasta confirmarse.</summary>
    FavorablePorConfirmar,

    /// <summary>
    /// DP 2.0: el organismo contestó pero no resolvió lo pedido. No es éxito: el derecho de petición sigue en
    /// <see cref="EstadoDp.Enviado"/>, esperando respuesta de fondo, y se puede insistir cuando venza el plazo.
    /// </summary>
    SinFondo,
}

/// <summary>
/// DP 2.0: en qué va una carta (un derecho de petición con 1 a 250 comparendos) o una insistencia. «Enviada» exige que el organismo
/// la tenga: un buzón suyo la recibió, o una persona registró la radicación.
/// </summary>
public enum EstadoCartaDp
{
    /// <summary>Ya tiene radicado y comparendos; falta generar su PDF.</summary>
    EnPreparacion,
    Enviando,

    /// <summary>El PDF está listo y una persona debe radicarlo en el portal del organismo.</summary>
    PorRadicar,
    Enviada,
    EnvioFallido,

    /// <summary>Nunca llegó al organismo y una persona la descartó: sus comparendos quedan libres para otra carta.</summary>
    Descartada,
}

/// <summary>DP 2.0: por dónde llega la carta al organismo. FLIT solo envía sola por correo; las demás las registra una persona.</summary>
public enum CanalRadicacionDp
{
    Correo,
    Portal,
    Presencial,
    CorreoCertificado,
}

/// <summary>DP 2.0: para qué usa el organismo cada correo de su directorio. El orden es la preferencia para el destinatario principal.</summary>
public enum UsoCorreoOrganismo
{
    Peticiones,
    PeticionesTransito,
    Comparendos,
    Fotodeteccion,
    OficinaTransito,
    CobroCoactivo,
    NotificacionesTransito,
    NotificacionesJudiciales,
}

/// <summary>DP 2.0: versión del texto legal de los derechos de petición. Solo con una aprobada se puede enviar.</summary>
public enum EstadoTextoDp
{
    Borrador,
    Aprobada,
    Retirada,
}

/// <summary>DP 2.0: versión del membrete de una empresa.</summary>
public enum EstadoMembrete
{
    Borrador,
    Publicado,
    Retirado,
}

/// <summary>DP 2.0: si la empresa entrega sus vehículos a terceros o los usa ella. Cambia lo que la carta puede afirmar sobre la tenencia.</summary>
public enum TipoFlota
{
    Arrendada,
    Propia,
}

/// <summary>DP 2.0: lo que dice el registro de cámaras de la ANSV sobre un organismo, una fecha y una infracción.</summary>
public enum VeredictoCamara
{
    SinRegistro,
    FueraDeVigencia,
    InfraccionNoAutorizada,
    ConUbicaciones,
    AnteriorAlRegistro,
}

public enum OrigenRespuestaOt
{
    Operador,
    AutomaticaDesaparicion,
}

/// <summary>CC: Cambio de contraventor · PC: Pago del contraventor · BC: Banco / empresa. El tipo DP desaparece.</summary>
public enum TipoPago
{
    CC,
    PC,
    BC,
}

public enum OrigenPago
{
    Manual,
    MasivoExcel,
    MigracionV1,
}

public enum EstadoPaqueteOcr
{
    Pendiente,
    EnProcesamiento,
    Procesado,
    ProcesadoConErrores,
    Cerrado,
}

public enum EstadoDocumentoOcr
{
    Pendiente,
    EnProcesamiento,
    Completo,
    Incompleto,
    Fallido,
    Duplicado,
    Registrado,
    Descartado,
    /// <summary>El documento escaneado se asoció a un comparendo que ya existía (estado final).</summary>
    Asociado,

    /// <summary>
    /// GDC-EVID §10: en un lote de «Asociar los N», esperando al trabajador de fondo. No es final, ni editable, ni asociable a mano.
    /// </summary>
    PorAsociar,
}

/// <summary>GDC-EVID §10: cómo terminó un documento de un lote de «Asociar los N».</summary>
public enum ResultadoAsociacionLote
{
    PorAsociar,
    Asociado,
    NoAsociado,
}

/// <summary>Los cuatro primeros se reintentan (hasta 3 veces); ilegible y archivo inválido no.</summary>
public enum TipoFalloOcr
{
    Timeout,
    Http5xx,
    RateLimit,
    Red,
    Ilegible,
    ArchivoInvalido,
}

public enum TipoComunicacion
{
    Aviso1,
    Aviso2,
    Aviso3,
    Aviso4,
    DpOt,
    CambioContraventorOt,

    /// <summary>DP 2.0: la insistencia de una carta, al organismo.</summary>
    InsistenciaDpOt,
    AlertaFalloIntegracion,
    AlertaFalloOcr,
    AlertaSinRepresentante,
    ReporteSemanal,
    ReporteMensual,
    ExportacionLista,

    /// <summary>Epic #14606, HU #14610: resumen diario de lo que el envío automático de DP omitió (una vez al día por empresa).</summary>
    ResumenEnvioAutomaticoDp,
    ConsultaProgramada,

    /// <summary>
    /// GDC-EVID: el documento escaneado que se asocia a un comparendo existente, al conductor, de inmediato. Es un correo por
    /// evento, NO un <see cref="TipoAviso"/>: no entra en la secuencia 1-2-3 ni cambia <see cref="EstadoNotificacionConductor"/>.
    /// </summary>
    Evidencia,

    /// <summary>Frente 6: el informe gerencial en PDF que la empresa programó por correo.</summary>
    InformeProgramado,

    /// <summary>HU #15277: el seguimiento diario de una empresa. Interno de FLIT: va sin empresa, como las alertas.</summary>
    SeguimientoDiario,
}

/// <summary>Solo correo en la primera entrega; WhatsApp y SMS quedan en el backlog [Excel C11].</summary>
public enum CanalComunicacion
{
    Email,
    Whatsapp,
    Sms,
}

/// <summary>Igual que el canal de core-notificaciones: SMTP de FLIT o la API de correo de la empresa (Renting).</summary>
public enum CanalCorreo
{
    FlitSmtp,
    EmpresaApi,
}

public enum EstadoComunicacion
{
    Pendiente,
    Enviado,
    Entregado,
    Abierto,
    Rebotado,
    Fallido,
}

public enum TipoPlantilla
{
    DpDocumento,
    CartaCambioContraventor,
    FormatoCambioContraventor,
    CorreoAviso1,
    CorreoAviso2,
    CorreoAviso3,
    CorreoAviso4,
    CorreoDpOt,
    CorreoCambioContraventorOt,
    CorreoAlertaFallo,
    CorreoAlertaSinRl,
    CorreoReporteSemanal,
    CorreoReporteMensual,

    /// <summary>HU #13884: la autorización de cambio de infractor (PDF) que firma el representante y va en los avisos.</summary>
    AutorizacionCambioInfractor,

    /// <summary>GDC-EVID: el correo con el documento del comparendo al asociar un escaneado (no es un aviso).</summary>
    CorreoEvidencia,
}

/// <summary>Dos conjuntos: el de FLIT (cualquier cliente) y el de Renting [Excel J2].</summary>
public enum ConjuntoPlantillas
{
    Flit,
    Renting,
}

public enum EstadoPlantillaVersion
{
    Borrador,
    Publicada,
    Retirada,
}

public enum TipoIntegracionConductor
{
    Manual,
    ApiRenting,
}

public enum AlcanceRepresentante
{
    Empresa,
    Identificacion,
}

public enum TipoDocumentoSoporte
{
    Cedula,
    Licencia,
    CamaraComercio,
    CertificadoRepresentacion,
    EscrituraPoder,
    ComprobantePago,
    RespuestaOt,
    SoporteAceptacionOt,
    Otro,
}

public enum OrigenDocumentoSoporte
{
    CargaManual,
    PortalConductor,
    Sistema,
}

/// <summary>Configuración de consultas de una empresa (HU #13521): solo se consulta con ACTIVA.</summary>
public enum EstadoConfiguracionConsultas
{
    Borrador,
    Activa,
    Pausada,
}

public enum TipoTrabajo
{
    IngestaSimitNit,
    IngestaSimitPlaca,
    IngestaMunicipalNit,
    IngestaMunicipalPlaca,
    AvisosConductor,
    ReintentoContraventor,
    ReporteSemanal,
    ReporteMensual,

    /// <summary>Réplica diaria del catálogo de organismos de tránsito de la plataforma (S-66, HU #13459).</summary>
    SincronizacionOrganismos,

    /// <summary>Envío automático de derechos de petición (Epic #14606, HU #14609): una corrida por día hábil, con tope por empresa.</summary>
    EnvioAutomaticoDp,
    ConsultasProgramadas,

    /// <summary>Frente 2: confirma los DP «favorable por confirmar» que siguen ausentes, sin pago y sin traslado.</summary>
    ConfirmacionDp,

    /// <summary>Épica #14915: lee el buzón donde los organismos responden los DP.</summary>
    LecturaBuzonDp,

    /// <summary>DP 2.0: copia del registro de cámaras autorizadas de la ANSV.</summary>
    RegistroCamaras,
}

public enum Disparo
{
    Programado,
    Manual,
}

public enum ResultadoCiclo
{
    EnCurso,
    Exitoso,
    Parcial,
    Fallido,
}

/// <summary>Solo un 200/201 con lista vacía es «sin comparendos»; lo demás es error y no toca esa fuente [Excel C3].</summary>
public enum ResultadoConsulta
{
    ExitosaConDatos,
    ExitosaVacia,
    Error,
}

public enum TipoErrorFuente
{
    Timeout,
    HttpNoExitoso,
    SoapFault,
    RespuestaInvalida,
    Red,
    Autenticacion,
    EstadoNoOk,
    Excepcion,
}

public enum TipoAlertaDestinatario
{
    Todas,
    SoloCriticas,
    SoloSimit,
    SoloMunicipal,
    SoloOcr,
}

public enum TipoEventoTimeline
{
    Ingreso,
    FuenteAdicional,
    DatosActualizados,
    CambioFuentePrincipal,
    PlazosCalculados,
    InactivadoDesaparicion,
    Reactivado,
    ReaparecioInactivoOperador,
    InactivadoOperador,
    ContraventorConsultado,
    ContraventorAsignado,
    ContraventorReemplazado,
    DocumentoConductorCargado,
    AvisoEnviado,
    ComunicacionEstado,
    PortalAbierto,
    CambioContraventorSolicitado,
    CambioContraventorRechazado,
    CambioContraventorAceptado,
    DpEnviado,
    DpEnvioFallido,
    DpBloqueadoSinRl,
    DpRespuestaRegistrada,
    DpFavorableAutomatico,
    DpAutomaticoOmitido,
    DpEnviandoSinReaccion,
    PagoRegistrado,
    CobroCoactivoDetectado,
    NotaManual,
    DocumentoAsociadoOcr,

    /// <summary>GDC-EVID: el correo con el documento del comparendo salió al conductor al asociarlo.</summary>
    EvidenciaEnviada,

    /// <summary>GDC-EVID: se asoció el documento pero no se envió el correo al conductor; el motivo queda en la nota.</summary>
    EvidenciaOmitida,

    /// <summary>Frente 2: el comparendo dejó de aparecer con el DP enviado; queda favorable por confirmar.</summary>
    DpFavorablePorConfirmar,

    /// <summary>Frente 2: el favorable por confirmar se confirmó (sistema o persona).</summary>
    DpConfirmado,

    /// <summary>Frente 2: el comparendo volvió a aparecer; el DP vuelve a esperar respuesta.</summary>
    DpRevertidoReaparicion,

    /// <summary>Frente 2: se registró un pago; el DP vuelve a esperar respuesta y no cuenta como ahorro.</summary>
    DpRevertidoPago,

    /// <summary>Frente 2: el organismo aceptó el cambio de contraventor; el DP vuelve a esperar respuesta y no cuenta como ahorro.</summary>
    DpRevertidoTraslado,

    /// <summary>HU #15207: el administrador anuló la respuesta del OT registrada; el DP vuelve a Enviado (o a por confirmar).</summary>
    DpRespuestaAnulada,

    /// <summary>HU #15207: el administrador anuló la confirmación del favorable; vuelve a por confirmar con el contador en 0.</summary>
    DpConfirmacionAnulada,

    /// <summary>Épica #14915: un correo del organismo quedó asociado al DP del comparendo.</summary>
    CorreoOrganismoAsociado,

    /// <summary>Frente 7: SIMIT confirmó la resolución sancionatoria (el comparendo pasó a multa). Lleva la fecha de la fuente.</summary>
    ResolucionSancionatoria,

    /// <summary>DP 2.0: el comparendo entró en una carta que se radica en el portal del organismo; todavía no se ha reclamado nada.</summary>
    DpPorRadicar,

    /// <summary>DP 2.0: una persona registró la radicación de la carta (portal, ventanilla o correo certificado).</summary>
    DpRadicado,

    /// <summary>DP 2.0: salió la insistencia de la carta con este comparendo; el plazo del organismo empieza de nuevo.</summary>
    DpInsistenciaEnviada,

    /// <summary>DP 2.0: no se pudo enviar la insistencia.</summary>
    DpInsistenciaFallida,

    /// <summary>DP 2.0: una persona descartó la carta, que nunca llegó al organismo; el comparendo queda libre para otra.</summary>
    DpDescartado,
}

/// <summary>Épica #14915: qué es un correo que llegó al buzón de respuestas.</summary>
public enum ClasificacionCorreo
{
    SinClasificar,
    AcuseEntrega,
    AcuseRadicacion,
    EnEstudio,
    RespuestaFondo,
    Otro,

    /// <summary>Tráfico ajeno a los DP (por ejemplo, V1 de trámites): no se guarda el adjunto ni pasa por la IA.</summary>
    Ruido,
}

/// <summary>Épica #14915: en qué va la asociación de un correo entrante.</summary>
public enum EstadoCorreoEntrante
{
    Pendiente,
    Asociado,
    SinAsociar,
    Descartado,
}

/// <summary>Épica #14915: con qué pista se asoció el correo a su DP.</summary>
public enum MetodoAsociacionCorreo
{
    RadicadoOrganismo,
    RadicadoDp,
    NumeroComparendo,
    Placa,
    DocumentoPeticionario,
    RemitenteYFecha,
    Manual,
}

public enum ActorTipo
{
    Usuario,
    Sistema,
    Scheduler,
    ApiExterna,
    Conductor,
}

public enum EstadoCargaMasiva
{
    Validando,
    Procesada,
    ProcesadaConErrores,
    Rechazada,
}

public enum EstadoLoteDp
{
    EnCurso,
    Completado,
    CompletadoConErrores,
}

public enum EstadoItemLote
{
    Pendiente,
    Omitido,
    Enviado,
    Fallido,
}

public enum EstadoExportacion
{
    EnCola,
    Generando,
    Lista,
    Fallida,
    Expirada,
}

public enum EstadoSolicitudCambio
{
    Solicitado,
    RechazadoOt,
    AceptadoOt,
    EnvioFallido,
}

public enum TipoAviso
{
    Aviso1,
    Aviso2,
    Aviso3,
    Aviso4,
}

/// <summary>Ventana de descuento vigente el día del envío.</summary>
public enum VentanaDescuento
{
    Descuento50,
    Descuento25,
    SinDescuento,
    SinFechaBase,
}
