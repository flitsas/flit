// DP 2.0: el contrato con /cartas-dp (services/core-comparendos/…/ContratoCartas.cs). Si un campo cambia allá, cambia aquí: lo comprueba
// ContratoPantallaDp2Tests. Fechas como aaaa-mm-dd; las enumeraciones, con su nombre de la API (etiquetas en lib/etiquetas.ts).
import { apiFetch, apiGetBlob, apiPostBlob, type Query } from "@/lib/api";
import type { CorreosOrganismo } from "@/lib/buzon";
import type { Bloqueo } from "@/lib/dp";
import type { Letra } from "@/lib/textosDp";

export interface PedidoPreparar {
  /** Los elegidos en la bandeja o uno solo desde el detalle. */
  comparendoIds: string[];
  /** Solo para las tipologías que siguen a mano (audiencia, notificación, acto), de a un comparendo. */
  tipologiaId?: string | null;
}

export interface Argumento {
  /** A a J. */
  letra: Letra;
  nombre: string;
  razon: string;
}

export interface RenglonPreparado {
  comparendoId: string;
  orden: number;
  numero: string;
  placa: string | null;
  fecha: string | null;
  codigo: string | null;
  valor: number | null;
  argumentos: Argumento[];
}

/** Un comparendo que no entra a ninguna carta, y por qué. */
export interface Fuera {
  comparendoId: string;
  numero: string;
  placa: string | null;
  /** El mismo código de bloqueo del derecho de petición de a uno; `SIN_ARGUMENTOS` si ninguno aplica. */
  codigo: string;
  motivo: string;
}

/** Una carta que saldría: un propietario, un organismo y hasta 250 comparendos. */
export interface CartaPreparada {
  /** La identifica al enviarla: propietario, organismo y parte. Cambia si cambian los comparendos. */
  clave: string;
  propietarioDocumento: string;
  propietarioNombre: string | null;
  organismoId: string;
  organismo: string;
  /** Desde 1. Más de 250 comparendos del mismo propietario y organismo dan varias. */
  parte: number;
  partes: number;
  canal: string;
  /** Falso = nadie ha verificado por dónde recibe peticiones ese organismo: se avisa antes de enviar. */
  canalComprobado: boolean;
  enlacePortal: string | null;
  instrucciones: string | null;
  correosDestino: string[];
  correosCopia: string[];
  representante: string | null;
  anexos: string[];
  total: number;
  valorTotal: number;
  comparendos: RenglonPreparado[];
  /** Lo que impide enviar ESTA carta (sin representante, sin correo del organismo, sin texto aprobado). */
  bloqueos: Bloqueo[];
  advertencias: string[];
}

export interface PreparacionCartas {
  cartas: CartaPreparada[];
  fuera: Fuera[];
}

/** Vista previa del PDF o del correo de una de las cartas preparadas. */
export interface PedidoVistaPrevia {
  comparendoIds: string[];
  clave: string;
  tipologiaId?: string | null;
}

export interface PedidoEnviarCartas {
  /** La pone la pantalla, una por intento de envío: repetirla devuelve lo ya creado y no envía dos veces. */
  claveSolicitud: string;
  comparendoIds: string[];
  /** Cuáles de las preparadas salen. Vacío = todas las que no tengan bloqueos. */
  claves?: string[] | null;
  tipologiaId?: string | null;
}

export interface CartaCreada {
  id: string;
  radicado: string;
  estado: string;
  total: number;
}

/** 202: las cartas quedan creadas y un trabajo de fondo arma el PDF y las envía. */
export interface EnvioCartas {
  cartas: CartaCreada[];
  /** Lo que cambió entre la vista previa y el envío (alguien envió uno, se pagó otro). */
  fuera: Fuera[];
}

export interface CartaFila {
  id: string;
  tenantId: string;
  empresa: string | null;
  radicado: string;
  propietarioDocumento: string;
  propietarioNombre: string | null;
  organismoId: string;
  organismo: string;
  canal: string;
  estado: string;
  total: number;
  valorTotal: number | null;
  /** Comparendos que no traen valor: si hay alguno, `valorTotal` no es el total de la carta. */
  sinValor: number;
  creadaEn: string;
  fechaRadicacion: string | null;
  /** La de la carta, tal como salió. */
  fechaLimiteRespuesta: string | null;
  /** La que cuenta hoy: la más próxima entre los que esperan, con lo que haya movido una insistencia. No cuentan los pagados ni los que dejaron de aparecer antes de que el organismo recibiera la carta. null = no corre ninguna. */
  limiteVigente: string | null;
  /** Pasó el plazo legal y queda al menos un comparendo sin respuesta. */
  plazoVencido: boolean;
  respondidos: number;
  favorables: number;
  desfavorables: number;
  sinFondo: number;
  /** Sin contar las descartadas. */
  insistencias: number;
  /** Vencida o con respuestas sin fondo, y sin una insistencia en camino. */
  puedeInsistir: boolean;
  envioAutomatico: boolean;
  /** Llegó un correo con la respuesta y nadie la ha registrado: mientras tanto no se insiste. */
  porConfirmar: boolean;
  /** Llegó un correo que no se reconoció como respuesta y nadie lo ha leído. Solo avisa. */
  correoPorLeer: boolean;
}

/** Para Inicio: lo que pide atención hoy. */
export interface ResumenCartas {
  porRadicar: number;
  envioFallido: number;
  vencidas: number;
  porInsistir: number;
  enCurso: number;
  /** Llegó un correo del organismo con una respuesta por registrar, o que falta leer. */
  porConfirmar: number;
}

/** «DejoDeAparecer» = antes de que el organismo recibiera la carta. Si coinciden varios llega el primero, en este orden. */
export type MotivoSinPlazo = "Pagado" | "Inactivado" | "DejoDeAparecer";

export interface RenglonCarta {
  derechoPeticionId: string;
  comparendoId: string;
  orden: number;
  numero: string;
  placa: string | null;
  fecha: string | null;
  codigo: string | null;
  valor: number | null;
  argumentos: string[];
  estado: string;
  sentido: string | null;
  fechaRespuesta: string | null;
  radicadoRespuesta: string | null;
  soporteRespuestaId: string | null;
  /** La dedujo FLIT porque dejó de aparecer, esté o no confirmada: la del organismo la reemplaza. La de una persona no, salvo «SinFondo». */
  respuestaAutomatica: boolean;
  /** Espera respuesta, pero ya no se le vigila el plazo ni se insiste por él. null = sí, o ya contestaron. */
  sinPlazo: MotivoSinPlazo | null;
}

export interface Anexo {
  nombre: string;
  archivoId: string;
}

export interface CorreoEnviado {
  id: string;
  asunto: string;
  destinatarios: string[];
  estado: string;
  enviadoEn: string | null;
  error: string | null;
}

export interface Insistencia {
  id: string;
  numero: number;
  radicado: string;
  canal: string;
  estado: string;
  total: number;
  creadaEn: string;
  fechaRadicacion: string | null;
  fechaLimiteRespuesta: string | null;
  radicadoOrganismo: string | null;
  documentoId: string | null;
  soporteRadicacionId: string | null;
  motivoFallo: string | null;
  /** Falló y volver a enviarla puede servir. false en una fallida = se descarta y se puede armar otra. */
  reintentable: boolean;
  /** La radicó una persona, es la última y nadie la ha contestado: si se registró mal, vuelve a estar por radicar. */
  puedeAnularRadicacion: boolean;
  /** false = está por radicar y, después de armarla, el organismo contestó por alguno de sus comparendos o avisó que está en estudio: el escrito dice algo falso. En los demás estados, siempre true. */
  sigueCierta: boolean;
  /** La envió el sistema al vencerse el plazo, no una persona. */
  envioAutomatico: boolean;
  comparendoIds: string[];
}

/** De qué carta es un comparendo, para su detalle. Reintentar, responder a varios e insistir se hacen en la ficha de la carta. */
export interface CartaDelComparendo {
  id: string;
  estado: string;
  canal: string;
  /** Comparendos de la carta, contando este. */
  total: number;
  reintentable: boolean;
  /** El de este comparendo, con lo que haya movido una insistencia. null = no espera respuesta. */
  limiteVigente: string | null;
  /** Los que se alegaron por este comparendo. */
  argumentos: ArgumentoUsado[];
  /** Las que lo incluyeron, sin contar las descartadas. */
  insistencias: number;
}

/** Un argumento que la carta alega, con el nombre que tenía en el texto con que salió. */
export interface ArgumentoUsado {
  letra: string;
  nombre: string;
}

export interface CartaDetalle {
  carta: CartaFila;
  enlacePortal: string | null;
  instrucciones: string | null;
  correosDestino: string[];
  correosCopia: string[];
  representante: string | null;
  /** «FLIT · versión 3» o «Propia · versión 2». Vacío en las cartas anteriores. */
  textoVersion: string | null;
  /** Solo en las cartas de una tipología que sigue a mano y en las anteriores. */
  tipologia: string | null;
  radicadoOrganismo: string | null;
  documentoId: string | null;
  soporteRadicacionId: string | null;
  motivoFallo: string | null;
  /** Falló y volver a enviarla puede servir. false en una carta fallida = hay que descartarla y armar otra. */
  reintentable: boolean;
  /** La radicó una persona y nadie ha contestado ni insistido: si se registró mal, vuelve a estar por radicar. */
  puedeAnularRadicacion: boolean;
  /** Los que usa al menos un comparendo, con el nombre que tenían en el texto con que salió. */
  argumentos: ArgumentoUsado[];
  anexos: Anexo[];
  comparendos: RenglonCarta[];
  insistencias: Insistencia[];
  correos: CorreoEnviado[];
}

/** Una respuesta del organismo para uno o varios comparendos de la carta. Viaja en el campo `renglones` del formulario. */
export interface RespuestaRenglon {
  comparendoId: string;
  /** `Favorable`, `Desfavorable` o `SinFondo`. */
  sentido: string;
}

/** La misma respuesta, con el PDF que llegó en un correo ya asociado a la carta. */
export interface PedidoRespuestaCartaDesdeCorreo {
  correoId: string;
  archivoId: string;
  radicadoOt: string;
  fecha: string;
  renglones: RespuestaRenglon[];
}

/** Suelta los comparendos de una carta que nunca llegó al organismo (envío fallido o por radicar). */
export interface PedidoDescartarCarta {
  motivo: string;
}

/** Deshace una radicación mal registrada, de la carta o de una insistencia: vuelve a estar por radicar. */
export interface PedidoAnularRadicacion {
  motivo: string;
}

export interface PedidoPrepararInsistencia {
  /** Vacío = todos los que siguen pendientes. Los mismos en la preparación, la vista previa y el envío. */
  comparendoIds?: string[] | null;
}

/** Con qué saldría la insistencia. Los comparendos ya resueltos no entran. */
export interface PreparacionInsistencia {
  numero: number;
  canal: string;
  enlacePortal: string | null;
  instrucciones: string | null;
  correosDestino: string[];
  correosCopia: string[];
  vencioEl: string;
  habilesVencidos: number;
  comparendos: RenglonCarta[];
  bloqueos: Bloqueo[];
  advertencias: string[];
}

export interface PedidoInsistir {
  claveSolicitud: string;
  /** Vacío = todos los que siguen pendientes. */
  comparendoIds?: string[] | null;
}

export interface CorreoOrganismo {
  correo: string;
  /** Para qué usa el organismo ese correo; el de peticiones es el destino y los demás pueden ir en copia. */
  uso: string;
}

export interface CanalOrganismo {
  organismoId: string;
  codigo: string;
  organismo: string;
  municipio: string | null;
  departamento: string | null;
  canal: string;
  correos: CorreoOrganismo[];
  enlacePortal: string | null;
  instrucciones: string | null;
  sitioOficial: string | null;
  nombreOficial: string | null;
  direccion: string | null;
  comprobado: boolean;
  comprobadoEn: string | null;
  tieneDirectorio: boolean;
}

export interface DatosCanalOrganismo {
  canal: string;
  correos: CorreoOrganismo[];
  enlacePortal: string | null;
  instrucciones: string | null;
  sitioOficial: string | null;
  nombreOficial: string | null;
  direccion: string | null;
  comprobado: boolean;
}
export interface Pagina<T> {
  items: T[];
  total: number;
  paginaActual: number;
  tamanoPagina: number;
}

export interface FiltrosCartas {
  empresa?: string;
  /** Radicado de la carta, número de comparendo o placa. */
  buscar?: string;
  estado?: string[];
  organismo?: string;
  propietario?: string;
  desde?: string;
  hasta?: string;
  vencidas?: boolean;
  /** Llegó un correo del organismo con una respuesta por registrar, o que falta leer. */
  porConfirmar?: boolean;
}

/** Cómo recibió la carta el organismo cuando no fue por correo. */
export type MedioRadicacion = "Portal" | "Presencial" | "CorreoCertificado";

export interface DatosRadicacion {
  fecha: string;
  radicadoOrganismo: string;
  medio: MedioRadicacion;
  soporte: File | null;
}

export interface DatosRespuesta {
  fecha: string;
  radicadoOt: string;
  archivo: File | null;
  renglones: RespuestaRenglon[];
}

const RUTA = "/cartas-dp";

function formRadicacion(d: DatosRadicacion): FormData {
  const form = new FormData();
  form.append("fecha", d.fecha);
  form.append("radicadoOrganismo", d.radicadoOrganismo.trim());
  form.append("medio", d.medio);
  if (d.soporte) form.append("soporte", d.soporte);
  return form;
}

export const cartasDp = {
  preparar: (pedido: PedidoPreparar, signal?: AbortSignal) => apiFetch<PreparacionCartas>(`${RUTA}/preparar`, { method: "POST", body: pedido, signal }),
  vistaPrevia: (pedido: PedidoVistaPrevia, signal?: AbortSignal) => apiPostBlob(`${RUTA}/vista-previa.pdf`, pedido, signal),
  vistaPreviaCorreo: (pedido: PedidoVistaPrevia, signal?: AbortSignal) => apiFetch<{ asunto: string; html: string }>(`${RUTA}/vista-previa-correo`, { method: "POST", body: pedido, signal }),
  enviar: (pedido: PedidoEnviarCartas) => apiFetch<EnvioCartas>(RUTA, { method: "POST", body: pedido }),
  listar: (filtros: FiltrosCartas, pagina: number, tamano: number, signal?: AbortSignal) =>
    apiFetch<Pagina<CartaFila>>(RUTA, { signal, query: { ...filtros, pagina, tamano } satisfies Query }),
  resumen: (empresa?: string, signal?: AbortSignal) => apiFetch<ResumenCartas>(`${RUTA}/resumen`, { signal, query: { empresa } }),
  detalle: (id: string, signal?: AbortSignal) => apiFetch<CartaDetalle>(`${RUTA}/${id}`, { signal }),
  documento: (id: string, signal?: AbortSignal) => apiGetBlob(`${RUTA}/${id}/documento.pdf`, undefined, signal),
  reintentar: (id: string) => apiFetch<CartaDetalle>(`${RUTA}/${id}/reintentar`, { method: "POST" }),
  radicar: (id: string, datos: DatosRadicacion) => apiFetch<CartaDetalle>(`${RUTA}/${id}/radicar`, { method: "POST", body: formRadicacion(datos) }),
  anularRadicacion: (id: string, motivo: string) => apiFetch<CartaDetalle>(`${RUTA}/${id}/radicacion/anular`, { method: "POST", body: { motivo } satisfies PedidoAnularRadicacion }),
  responder: (id: string, d: DatosRespuesta) => {
    const form = new FormData();
    form.append("fecha", d.fecha);
    form.append("radicadoOt", d.radicadoOt.trim());
    form.append("renglones", JSON.stringify(d.renglones));
    if (d.archivo) form.append("archivo", d.archivo);
    return apiFetch<CartaDetalle>(`${RUTA}/${id}/respuestas`, { method: "POST", body: form });
  },
  descartar: (id: string, motivo: string) => apiFetch<CartaDetalle>(`${RUTA}/${id}/descartar`, { method: "POST", body: { motivo } satisfies PedidoDescartarCarta }),
  correos: (id: string, signal?: AbortSignal) => apiFetch<CorreosOrganismo>(`${RUTA}/${id}/correos-organismo`, { signal }),
  responderDesdeCorreo: (id: string, pedido: PedidoRespuestaCartaDesdeCorreo) => apiFetch<CartaDetalle>(`${RUTA}/${id}/respuesta-desde-correo`, { method: "POST", body: pedido }),
  desasociarCorreo: (id: string, correoId: string) => apiFetch<void>(`${RUTA}/${id}/correos-organismo/${correoId}/desasociar`, { method: "POST" }),
  prepararInsistencia: (id: string, pedido: PedidoPrepararInsistencia, signal?: AbortSignal) => apiFetch<PreparacionInsistencia>(`${RUTA}/${id}/insistencias/preparar`, { method: "POST", body: pedido, signal }),
  vistaPreviaInsistencia: (id: string, pedido: PedidoPrepararInsistencia, signal?: AbortSignal) => apiPostBlob(`${RUTA}/${id}/insistencias/vista-previa.pdf`, pedido, signal),
  insistir: (id: string, pedido: PedidoInsistir) => apiFetch<CartaDetalle>(`${RUTA}/${id}/insistencias`, { method: "POST", body: pedido }),
  reintentarInsistencia: (id: string, insistencia: string) => apiFetch<CartaDetalle>(`${RUTA}/${id}/insistencias/${insistencia}/reintentar`, { method: "POST" }),
  descartarInsistencia: (id: string, insistencia: string, motivo: string) => apiFetch<CartaDetalle>(`${RUTA}/${id}/insistencias/${insistencia}/descartar`, { method: "POST", body: { motivo } satisfies PedidoDescartarCarta }),
  radicarInsistencia: (id: string, insistencia: string, datos: DatosRadicacion) => apiFetch<CartaDetalle>(`${RUTA}/${id}/insistencias/${insistencia}/radicar`, { method: "POST", body: formRadicacion(datos) }),
  anularRadicacionInsistencia: (id: string, insistencia: string, motivo: string) => apiFetch<CartaDetalle>(`${RUTA}/${id}/insistencias/${insistencia}/radicacion/anular`, { method: "POST", body: { motivo } satisfies PedidoAnularRadicacion }),
  documentoInsistencia: (id: string, insistencia: string, signal?: AbortSignal) => apiGetBlob(`${RUTA}/${id}/insistencias/${insistencia}/documento.pdf`, undefined, signal),
};

/** Por dónde recibe peticiones cada organismo (solo SuperAdmin). */
export const canalesDp = {
  listar: (query: { buscar?: string; sinComprobar?: boolean; pagina: number; tamano: number }, signal?: AbortSignal) => apiFetch<Pagina<CanalOrganismo>>("/admin/canales-dp", { signal, query }),
  guardar: (organismoId: string, datos: DatosCanalOrganismo) => apiFetch<CanalOrganismo>(`/admin/canales-dp/${organismoId}`, { method: "PUT", body: datos }),
};
