// Etiquetas y colores de los estados (especificación GDC §4.9). Funciones puras: las usan la bandeja, el detalle y las
// pruebas. Colores: sin procesar gris; DP o solicitud en curso azul; favorable o aceptado verde; vencido, desfavorable o
// rechazado rojo; inactivo gris claro.
import type { StatusTone } from "@flit/ui";

export interface Etiqueta {
  texto: string;
  tono: StatusTone;
}

const NEUTRO: Etiqueta = { texto: "—", tono: "neutral" };

function de(mapa: Record<string, Etiqueta>, valor: string | null | undefined): Etiqueta {
  return (valor && mapa[valor]) || (valor ? { texto: valor, tono: "neutral" } : NEUTRO);
}

export const ESTADO_LEGAL: Record<string, Etiqueta> = {
  SinNotificar: { texto: "Sin notificación", tono: "neutral" },
  EnTiempo: { texto: "En tiempo", tono: "success" },
  Vencido: { texto: "Vencido", tono: "danger" },
  Caducado: { texto: "Caducado", tono: "warning" },
  Prescrito: { texto: "Prescrito", tono: "info" },
};

export const ESTADO_PROCESO: Record<string, Etiqueta> = {
  SinProcesar: { texto: "Sin procesar", tono: "neutral" },
  DerechoPeticion: { texto: "Derecho de petición", tono: "info" },
  RespuestaFavorable: { texto: "Respuesta OT: favorable", tono: "success" },
  RespuestaDesfavorable: { texto: "Respuesta OT: desfavorable", tono: "danger" },
  // DP 2.0: contestó sin resolver lo pedido; no es éxito y se puede insistir.
  RespuestaSinFondo: { texto: "Respuesta OT: sin fondo", tono: "warning" },
  // Frente 2: el comparendo dejó de aparecer con el DP enviado; no es éxito hasta confirmarse.
  RespuestaPorConfirmar: { texto: "Respuesta OT: favorable por confirmar", tono: "warning" },
  NoEncontrado: { texto: "No encontrado en fuente", tono: "neutral" },
  Inactivado: { texto: "Inactivado", tono: "neutral" },
};

export const ULTIMO_AVISO: Record<string, Etiqueta> = {
  SinNotificar: { texto: "Sin aviso", tono: "neutral" },
  Aviso1: { texto: "Aviso 1", tono: "info" },
  Aviso2: { texto: "Aviso 2", tono: "info" },
  Aviso3: { texto: "Aviso 3", tono: "warning" },
};

// «Último hito de notificación» (§4.9): reemplaza al estado acumulativo de la Epic. Mismo texto que el Excel
// (ConsultaBandeja.TextoHito).
export const ULTIMO_HITO: Record<string, Etiqueta> = {
  SinProcesar: { texto: "Sin procesar", tono: "neutral" },
  DpEnviado: { texto: "Notificado a secretaría — derecho de petición", tono: "info" },
  Aviso1: { texto: "Notificación al conductor 1 — aviso inicial", tono: "info" },
  Aviso2: { texto: "Notificación al conductor 2 — descuento 25%", tono: "info" },
  Aviso3: { texto: "Notificación al conductor 3 — sin descuento", tono: "warning" },
  Aviso4: { texto: "Notificación 4 — solicitud de cambio de contraventor", tono: "info" },
};

export const CAMBIO_CONTRAVENTOR: Record<string, Etiqueta> = {
  NoAplica: { texto: "No aplica", tono: "neutral" },
  SinSolicitar: { texto: "Sin solicitar", tono: "neutral" },
  Solicitado: { texto: "En proceso", tono: "info" },
  RechazadoOt: { texto: "Rechazado OT", tono: "danger" },
  AceptadoOt: { texto: "Exitoso", tono: "success" },
};

export const VENTANA_DESCUENTO: Record<string, Etiqueta> = {
  Descuento50: { texto: "Descuento 50%", tono: "success" },
  Descuento25: { texto: "Descuento 25%", tono: "warning" },
  SinDescuento: { texto: "Sin descuento", tono: "danger" },
  SinFechaBase: { texto: "Sin fecha base", tono: "neutral" },
};

/** Frente 7: en qué punto del proceso de SIMIT está el comparendo. «Multa» solo cuando hay resolución (nunca por fechas). */
export const ETAPA_SIMIT: Record<string, Etiqueta> = {
  Comparendo: { texto: "Comparendo", tono: "info" },
  Multa: { texto: "Multa", tono: "warning" },
  CobroCoactivo: { texto: "Cobro coactivo", tono: "danger" },
};

export const LISTA_SIMIT: Record<string, Etiqueta> = {
  Comparendos: { texto: "Comparendos", tono: "neutral" },
  Multas: { texto: "Multas", tono: "neutral" },
  Resoluciones: { texto: "Resoluciones", tono: "neutral" },
};

export const FUENTE: Record<string, Etiqueta> = {
  Simit: { texto: "SIMIT", tono: "info" },
  Municipal: { texto: "Municipal", tono: "info" },
  Ocr: { texto: "OCR", tono: "neutral" },
  MigracionV1: { texto: "V1", tono: "neutral" },
};

// Epic GDC-4: verde asignado, naranja pendiente de asignación manual, rojo rechazado por el OT (CAMBIO_CONTRAVENTOR).
export const CONSULTA_CONTRAVENTOR: Record<string, Etiqueta> = {
  NoAplica: { texto: "Pendiente de asignación manual", tono: "warning" },
  Pendiente: { texto: "Consultando", tono: "info" },
  Encontrado: { texto: "Asignado automáticamente", tono: "success" },
  NoEncontrado: { texto: "No encontrado: asignar a mano", tono: "warning" },
  // GDC punto 20: Error es temporal (se reintenta, un intento por día); Agotada es definitivo tras 3 intentos.
  Error: { texto: "No se pudo consultar: se reintenta", tono: "danger" },
  Agotada: { texto: "Consulta agotada: asignar a mano", tono: "danger" },
  // GDC «sin hora»: el comparendo no trae hora y ese día cambió el conductor.
  SinHora: { texto: "Sin hora: revisar conductor", tono: "warning" },
};

export const RESULTADO_DP: Record<string, Etiqueta> = {
  Favorable: { texto: "Favorable", tono: "success" },
  // Frente 2: amarillo; el verde queda para lo confirmado y lo que registra la gestora.
  FavorablePorConfirmar: { texto: "Favorable por confirmar", tono: "warning" },
  Desfavorable: { texto: "Desfavorable", tono: "danger" },
  SinFondo: { texto: "Sin respuesta de fondo", tono: "warning" },
};

/** DP 2.0: en qué va una carta o una insistencia. «Enviada» exige que el organismo la tenga. */
export const ESTADO_CARTA: Record<string, Etiqueta> = {
  EnPreparacion: { texto: "Preparando el PDF", tono: "info" },
  Enviando: { texto: "Enviando", tono: "info" },
  PorRadicar: { texto: "Por radicar", tono: "warning" },
  Enviada: { texto: "Enviada", tono: "success" },
  EnvioFallido: { texto: "Envío fallido", tono: "danger" },
  Descartada: { texto: "Descartada", tono: "neutral" },
};

/** DP 2.0: por dónde recibe peticiones el organismo. */
export const MEDIO_RADICACION: Record<string, string> = {
  Correo: "Correo electrónico",
  Portal: "Portal del organismo",
  Presencial: "Ventanilla",
  CorreoCertificado: "Correo certificado",
};

/** DP 2.0: quién tiene los vehículos del propietario; cambia lo que la carta puede afirmar. */
export const TIPO_FLOTA: Record<string, string> = {
  Arrendada: "Arrendada",
  Propia: "Propia",
};

/** DP 2.0: para qué usa el organismo cada correo de su directorio. */
export const USO_CORREO_ORGANISMO: Record<string, string> = {
  Peticiones: "Peticiones",
  PeticionesTransito: "Peticiones de tránsito",
  Comparendos: "Comparendos",
  Fotodeteccion: "Fotodetección",
  OficinaTransito: "Oficina de tránsito",
  CobroCoactivo: "Cobro coactivo",
  NotificacionesTransito: "Notificaciones de tránsito",
  NotificacionesJudiciales: "Notificaciones judiciales",
};

export const ESTADO_DP: Record<string, Etiqueta> = {
  Enviando: { texto: "Enviando", tono: "info" },
  PorRadicar: { texto: "Por radicar", tono: "warning" },
  Enviado: { texto: "Enviado", tono: "info" },
  EnvioFallido: { texto: "Envío fallido", tono: "danger" },
  Respondido: { texto: "Respondido", tono: "success" },
};

export const CANAL: Record<string, Etiqueta> = {
  SimitNit: { texto: "SIMIT por NIT", tono: "info" },
  SimitPlaca: { texto: "SIMIT por placa", tono: "info" },
  MunicipalNit: { texto: "Municipal por NIT", tono: "info" },
  MunicipalPlaca: { texto: "Municipal por placa", tono: "info" },
};

export const RESULTADO_CICLO: Record<string, Etiqueta> = {
  EnCurso: { texto: "En curso", tono: "info" },
  Exitoso: { texto: "Exitoso", tono: "success" },
  Parcial: { texto: "Parcial", tono: "warning" },
  Fallido: { texto: "Fuente no disponible", tono: "danger" },
};

export const ESTADO_SOLICITUD: Record<string, Etiqueta> = {
  Solicitado: { texto: "Solicitado", tono: "info" },
  RechazadoOt: { texto: "Rechazado OT", tono: "danger" },
  AceptadoOt: { texto: "Aceptado OT", tono: "success" },
  EnvioFallido: { texto: "Envío fallido", tono: "danger" },
};

export const TRABAJO: Record<string, string> = {
  IngestaSimitNit: "Ingesta SIMIT por NIT",
  IngestaSimitPlaca: "Ingesta SIMIT por placa",
  IngestaMunicipalNit: "Ingesta municipal por NIT",
  IngestaMunicipalPlaca: "Ingesta municipal por placa",
  AvisosConductor: "Avisos al conductor",
  ReintentoContraventor: "Reintento de consulta de conductor",
  ReporteSemanal: "Reporte semanal",
  ReporteMensual: "Reporte mensual",
  ConsultasProgramadas: "Envío de consultas programadas",
  SincronizacionOrganismos: "Réplica de organismos de tránsito",
  EnvioAutomaticoDp: "Envío automático de derechos de petición",
  ConfirmacionDp: "Confirmación de derechos de petición favorables",
  LecturaBuzonDp: "Lectura de respuestas del organismo por correo",
  RegistroCamaras: "Registro de cámaras autorizadas",
};

export const TIPO_ALERTA: Record<string, string> = {
  Todas: "Todas",
  SoloCriticas: "Solo críticas",
  SoloSimit: "Solo SIMIT",
  SoloMunicipal: "Solo municipal",
  SoloOcr: "Solo OCR",
};

export const EVENTO_TIMELINE: Record<string, string> = {
  Ingreso: "Ingreso",
  FuenteAdicional: "Otra fuente",
  DatosActualizados: "Datos actualizados",
  CambioFuentePrincipal: "Cambio de fuente",
  PlazosCalculados: "Plazos",
  InactivadoDesaparicion: "Desapareció de la fuente",
  Reactivado: "Reactivado",
  ReaparecioInactivoOperador: "Reapareció",
  InactivadoOperador: "Inactivado",
  ContraventorConsultado: "Consulta de conductor",
  ContraventorAsignado: "Conductor asignado",
  ContraventorReemplazado: "Conductor reemplazado",
  DocumentoConductorCargado: "Documento del conductor",
  DocumentoAsociadoOcr: "Documento escaneado asociado",
  AvisoEnviado: "Aviso enviado",
  EvidenciaEnviada: "Correo con el documento registrado para envío",
  EvidenciaOmitida: "Documento asociado sin correo al conductor",
  ComunicacionEstado: "Estado del correo",
  PortalAbierto: "Portal abierto",
  CambioContraventorSolicitado: "Cambio solicitado",
  CambioContraventorRechazado: "Cambio rechazado",
  CambioContraventorAceptado: "Cambio aceptado",
  DpEnviado: "DP enviado",
  DpEnvioFallido: "DP no enviado",
  DpBloqueadoSinRl: "DP bloqueado",
  DpRespuestaRegistrada: "Respuesta del OT",
  DpFavorableAutomatico: "DP favorable",
  DpFavorablePorConfirmar: "DP favorable por confirmar",
  DpConfirmado: "DP favorable confirmado",
  DpRevertidoReaparicion: "DP vuelve a esperar respuesta: el comparendo reapareció",
  DpRevertidoPago: "DP vuelve a esperar respuesta: se registró un pago",
  DpRevertidoTraslado: "DP vuelve a esperar respuesta: se aceptó el cambio de contraventor",
  // HU #15207: el administrador anuló la respuesta o la confirmación (mismo texto que el PDF de seguimiento).
  DpRespuestaAnulada: "Respuesta del organismo anulada",
  DpConfirmacionAnulada: "Confirmación del favorable anulada",
  CorreoOrganismoAsociado: "Respuesta del organismo recibida por correo",
  PagoRegistrado: "Pago",
  CobroCoactivoDetectado: "Cobro coactivo",
  // Frente 7: al pasar a multa, con la fecha de la resolución que dio la fuente.
  ResolucionSancionatoria: "Resolución sancionatoria",
  // Frente 4: los dos que salían con su nombre interno (el mismo texto que el PDF de seguimiento).
  DpAutomaticoOmitido: "DP automático omitido",
  DpEnviandoSinReaccion: "DP sin confirmación de envío",
  // DP 2.0: cartas e insistencias (el mismo texto que el PDF de seguimiento).
  DpPorRadicar: "Carta lista para radicar en el portal",
  DpRadicado: "Carta radicada ante el organismo",
  DpInsistenciaEnviada: "Insistencia enviada",
  DpInsistenciaFallida: "Insistencia no enviada",
  DpDescartado: "Carta descartada",
  NotaManual: "Observación",
};

export const ESTADO_COMUNICACION: Record<string, Etiqueta> = {
  Pendiente: { texto: "Pendiente", tono: "warning" },
  Enviado: { texto: "Enviado", tono: "info" },
  Entregado: { texto: "Entregado", tono: "success" },
  Abierto: { texto: "Abierto", tono: "success" },
  Rebotado: { texto: "Rebotado", tono: "danger" },
  Fallido: { texto: "Fallido", tono: "danger" },
};

// Cuenta por la que salió el correo (matriz D-36): el único canal de esta entrega es el correo [Excel C11].
export const CANAL_CORREO: Record<string, string> = {
  FlitSmtp: "Cuenta de FLIT",
  EmpresaApi: "Cuenta de la empresa",
};

export const TIPO_COMUNICACION: Record<string, string> = {
  Aviso1: "Aviso 1 al conductor",
  Aviso2: "Aviso 2 al conductor",
  Aviso3: "Aviso 3 al conductor",
  Aviso4: "Aviso 4 (cambio de contraventor)",
  Evidencia: "Documento del comparendo al conductor",
  DpOt: "Derecho de petición al OT",
  InsistenciaDpOt: "Insistencia al OT",
  ResumenEnvioAutomaticoDp: "Resumen del envío automático",
  CambioContraventorOt: "Cambio de contraventor al OT",
  AlertaFalloIntegracion: "Alerta de integración",
  AlertaFalloOcr: "Alerta de OCR",
  AlertaSinRepresentante: "Alerta sin representante legal",
  ReporteSemanal: "Reporte semanal",
  ReporteMensual: "Reporte mensual",
  ConsultaProgramada: "Consulta programada",
  InformeProgramado: "Informe gerencial programado",
  SeguimientoDiario: "Seguimiento diario",
  ExportacionLista: "Exportación lista",
};

export const TIPO_PLANTILLA: Record<string, string> = {
  DpDocumento: "Documento del derecho de petición",
  CartaCambioContraventor: "Carta al conductor (cambio de contraventor)",
  FormatoCambioContraventor: "Formato de cambio de contraventor",
  AutorizacionCambioInfractor: "Autorización de cambio de infractor (adjunta a los avisos)",
  CorreoAviso1: "Correo: aviso 1",
  CorreoAviso2: "Correo: aviso 2",
  CorreoAviso3: "Correo: aviso 3",
  CorreoAviso4: "Correo: aviso 4",
  CorreoEvidencia: "Correo: documento del comparendo",
  CorreoDpOt: "Correo: DP al OT",
  CorreoCambioContraventorOt: "Correo: cambio de contraventor al OT",
  CorreoAlertaFallo: "Correo: alerta de fallo",
  CorreoAlertaSinRl: "Correo: alerta sin representante",
  CorreoReporteSemanal: "Correo: reporte semanal",
  CorreoReporteMensual: "Correo: reporte mensual",
};

/**
 * HU #13786 (B14-2): tipos que existen en el modelo pero no tienen plantilla ni los usa el código (esos correos se arman
 * fijos). No se ofrecen en el filtro de plantillas.
 */
export const TIPOS_PLANTILLA_SIN_USO = new Set(["CorreoAlertaFallo", "CorreoReporteSemanal", "CorreoReporteMensual"]);

/** Las plantillas de correo se ven como HTML; las demás son documentos PDF. */
export const esPlantillaDeCorreo = (tipo: string) => tipo.startsWith("Correo");

export const estadoComunicacion = (v: string | null | undefined) => de(ESTADO_COMUNICACION, v);

export const estadoLegal = (v: string | null | undefined) => de(ESTADO_LEGAL, v);
export const estadoProceso = (v: string | null | undefined) => de(ESTADO_PROCESO, v);
export const ultimoHito = (v: string | null | undefined) => de(ULTIMO_HITO, v);
export const ultimoAviso = (v: string | null | undefined) => de(ULTIMO_AVISO, v);
export const cambioContraventor = (v: string | null | undefined) => de(CAMBIO_CONTRAVENTOR, v);
export const ventanaDescuento = (v: string | null | undefined) => de(VENTANA_DESCUENTO, v);
export const etapaSimit = (v: string | null | undefined) => de(ETAPA_SIMIT, v);
export const listaSimit = (v: string | null | undefined) => de(LISTA_SIMIT, v);

/** Tono de «Caducado» y «Prescrito» donde se muestran como plazo legal (la fila ya no tiene semáforo). */
const TONO_PLAZO: Record<string, StatusTone> = { Caducado: "danger", Prescrito: "info" };

/**
 * Frente 7, «Plazo legal» de la bandeja: solo hechos con fecha. «Caducado el {fecha}» o «Prescrito el {fecha}»; en los
 * demás estados no hay nada que decir (null). Sin fecha en la fuente dice solo el estado. No dice qué hacer.
 */
export function plazoLegal(
  estado: string,
  fechaCaducidad: string | null | undefined,
  fechaPrescripcion: string | null | undefined,
  formato: (f: string) => string,
): Etiqueta | null {
  if (estado !== "Caducado" && estado !== "Prescrito") return null;
  const fecha = estado === "Caducado" ? fechaCaducidad : fechaPrescripcion;
  return { texto: fecha ? `${estado} el ${formato(fecha)}` : estado, tono: TONO_PLAZO[estado] };
}
export const fuente = (v: string | null | undefined) => de(FUENTE, v);
export const consultaContraventor = (v: string | null | undefined) => de(CONSULTA_CONTRAVENTOR, v);
export const resultadoDp = (v: string | null | undefined) => de(RESULTADO_DP, v);
export const estadoDp = (v: string | null | undefined) => de(ESTADO_DP, v);
export const canal = (v: string | null | undefined) => de(CANAL, v);
export const resultadoCiclo = (v: string | null | undefined) => de(RESULTADO_CICLO, v);
export const estadoSolicitud = (v: string | null | undefined) => de(ESTADO_SOLICITUD, v);

/**
 * Texto del semáforo legal: en tiempo dice cuántos días hábiles quedan («Vence hoy» el último día, «1 día hábil»,
 * «5 días hábiles»); los demás estados, su etiqueta.
 */
export function textoSemaforo(estado: string, diasRestantes: number | null | undefined): string {
  if (estado !== "EnTiempo" || diasRestantes === null || diasRestantes === undefined) return estadoLegal(estado).texto;
  if (diasRestantes <= 0) return "Vence hoy";
  return diasRestantes === 1 ? "1 día hábil" : `${diasRestantes} días hábiles`;
}

/** Tono del semáforo: en tiempo pero a 2 días hábiles o menos se pinta en ámbar (próximo a vencer). */
export function tonoSemaforo(estado: string, proximoAVencer: boolean): StatusTone {
  if (estado === "EnTiempo" && proximoAVencer) return "warning";
  return estadoLegal(estado).tono;
}

/** Opciones de un selector a partir de un mapa de etiquetas. */
export function opciones(mapa: Record<string, Etiqueta | string>): { valor: string; texto: string }[] {
  return Object.entries(mapa).map(([valor, e]) => ({ valor, texto: typeof e === "string" ? e : e.texto }));
}

/**
 * Nombre del autor de un evento como lo lee la gestora. Los eventos anteriores al ajuste guardaron nombres técnicos
 * («Scheduler», «API de contratos»); la gestora no ve cómo funciona el sistema por dentro.
 */
export function nombreActor(nombre: string | null | undefined): string {
  if (!nombre) return "";
  return { Scheduler: "Automático", "API de contratos": "Consulta automática" }[nombre] ?? nombre;
}

/**
 * Texto de un evento o motivo guardado antes de que los textos dejaran de nombrar la tecnología (la API de contratos, el
 * scheduler). El historial no se reescribe en la base: se traduce al mostrarlo.
 */
export function textoParaGestora(texto: string | null | undefined): string {
  if (!texto) return "";
  return texto
    .replace(/^La consulta a la API de contratos falló:[\s\S]*$/, "No se pudo consultar el conductor: se reintenta más tarde o se asigna a mano.")
    .replace(/la consulta a la API de contratos/g, "la consulta automática del conductor")
    .replace(/La API de contratos/g, "La consulta automática")
    .replace(/la API de contratos/g, "la consulta automática")
    .replace(/Conductor asignado \(API\)/g, "Conductor asignado (automático)")
    .replace(/enviado por el scheduler/g, "enviado automáticamente");
}
