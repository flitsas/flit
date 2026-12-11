// Tablero del lote (HU #13748, F04-H2). Tipos y llamadas del contrato de HU #13743 (GET /diagnosticos/{id}/grilla?desde=,
// POST /diagnosticos/{id}/cerrar-panel) y del reproceso de HU #13746 (POST /consultas/{cid}/reprocesar), en snake_case.
// La grilla nunca trae el origen de la celda ni quién la llenó (R-20): la pantalla no muestra ningún indicador de dato
// manual. La API vuelve a validar cada permiso.
import { ApiError, apiFetch } from "@/lib/api";
import type { EstimadoFuente } from "@/lib/carga/api";
import type { Fuente } from "@/lib/configuracion";
import type { EstadoDiagnostico, ModoDiagnostico } from "@/lib/diagnosticos/api";
import type { SaneamientoFila } from "@/lib/saneamiento/api";

export type EstadoCelda = "PENDIENTE" | "EN_CURSO" | "COMPLETADO" | "ERROR" | "NA";
/** Contrato 1.9.0: YA_LIQUIDADA_HOY y EN_CURSO_HOY (regla del mismo día del impuesto, D10.2 y D10.3). */
export type MotivoNa = "SERVICIO_PUBLICO" | "DEPARTAMENTO_NO_SOPORTADO" | "SIN_DOCUMENTO_LOCATARIO" | "YA_LIQUIDADA_HOY" | "EN_CURSO_HOY";

/** tipo_error de la celda que depende de un RUNT en error: no se reprocesa sola (409), se reprocesa el RUNT. */
export const BLOQUEADA_POR_RUNT = "BLOQUEADA_POR_RUNT";

export interface CeldaGrilla {
  id: string;
  fuente: Fuente;
  estado: EstadoCelda;
  /** Punto 5: nombre de negocio del estado (opcional). El chip del semáforo conserva su texto homologado (HU #14512). */
  estado_etiqueta?: string | null;
  motivo_na: MotivoNa | null;
  /** Punto 5: nombre de negocio del motivo de la N/A (opcional; sin él, el diccionario local). */
  motivo_na_etiqueta?: string | null;
  tipo_error: string | null;
  /** Fecha y hora del dato; en la celda reutilizada, la del dato original (D-10). */
  dato_obtenido_en: string | null;
  reutilizada: boolean;
  version: number;
  /** Impuesto COMPLETADO con deuda confirmada. El semáforo no se pinta en verde. */
  tiene_deuda?: boolean;
  /**
   * HU #14809: intento en curso (1..3) de una celda PENDIENTE o EN_CURSO que ya se reintentó. Viene junto con `intentos_max`
   * y solo entonces; en ERROR, COMPLETADO, NA o sin reintentos no viene.
   */
  intento?: number;
  /** HU #14809: MaxReintentos configurado (0..3). Viaja junto con `intento`. */
  intentos_max?: number;
}

export interface FilaVehiculo {
  id: string;
  orden: number;
  identificador: string;
  tipo_identificador: string;
  /** Punto 5: nombre de negocio del tipo de identificador (opcional; sin él, `TIPOS_IDENTIFICADOR` de lib/rotulos). */
  tipo_identificador_etiqueta?: string | null;
  placa: string | null;
  vin: string | null;
  /** Todas sus celdas en COMPLETADO o NA (R-7), calculado con todas, no solo con las recibidas. */
  terminado: boolean;
  /** HU #14563 B1: veredicto vigente; null (o sin la clave) = Pendiente o modo Simple. */
  veredicto?: "VIABLE" | "BLOQUEADO" | null;
  /** HU #14563 B7 (D6): el dictamen vigente lo ajustó soporte FLIT. Opcional hasta que B7 lo exponga. */
  dictamen_ajustado?: boolean;
  /** HU #14563 B1: versión de fila (sube con cualquier cambio de la fila). Sin la clave, se fusiona como antes. */
  version?: number;
  /**
   * Contrato 1.6.0 §1.2 (HU #14584/#14585): el documento declarado (propietario actual) no coincide con ningún propietario
   * que reporta el RUNT. `true` pinta el ícono junto a la placa; `false` (coincide) y `null` (sin declarado, sin RUNT o tipo no
   * homologable) no pintan nada. La comparación es del backend: la fila ya no trae documentos (C5, SP-4). Opcional en el tipo
   * solo para tolerar un backend previo a 1.6.0; sin la clave se trata como `null`.
   */
  cambio_propietario?: boolean | null;
  /**
   * Punto 3 (ola 2026-11-11): alguna celda en ERROR o en PENDIENTE/EN_CURSO sin respuesta hace más de 10 min. Solo entonces
   * hay «Reintentar placa». Sin la clave (backend previo o fila sin cambios), se trata como false.
   */
  pegada?: boolean;
  /**
   * Punto 4 (incremento 2, contrato provisional; ver lib/tablero/derivacion.ts): el borrador en Trámites que originó la placa,
   * si existe. Sin la clave (backend previo), no hay acción de trámite.
   */
  tramite?: TramiteFila | null;
  /** Punto 4: la placa se puede derivar (VIABLE, terminada y sin trámite). */
  elegible_tramite?: boolean;
  /** Punto 4: código o texto del motivo por el que no es elegible (NO_VIABLE, NO_TERMINADO, YA_TIENE_TRAMITE, EN_CURSO…). */
  motivo_no_elegible?: string | null;
  /**
   * Punto 4 (contrato del incremento 2): derivación de la fila; null con la derivación apagada. Manda sobre las claves planas
   * de arriba (que se conservan por compatibilidad). Se lee con `derivacionDeFila` (lib/tablero/derivacion.ts).
   */
  derivacion?: {
    elegible: boolean;
    motivo_no_elegible: string | null;
    estado: "PENDIENTE" | "ENVIADO" | "CREADO" | "OMITIDO" | "FALLIDO" | null;
    tramite: TramiteFila | null;
  } | null;
  /**
   * Saneamiento (plan §6.1, HU #14577): estado no anulado, elegibilidad y motivo. Opcional: un backend anterior, o una fila
   * del sondeo sin cambios, no lo trae; sin la clave la fila se trata como sin saneamiento.
   */
  saneamiento?: SaneamientoFila | null;
  celdas: CeldaGrilla[];
  /**
   * Organismo de tránsito que dejó el RUNT (`transit_office_name`). Ausente hasta que esa consulta cierra.
   * La columna «Secretaría» lo muestra tal cual.
   */
  secretaria?: string | null;
}

/** Trámite creado desde el diagnóstico (Punto 4): id del borrador en Trámites y su número visible. */
export interface TramiteFila {
  id: string;
  numero: string | number;
  /** Enlace al borrador que arma el backend ({UrlTramites}/tramites/{id}?t={empresa}); puede ser relativo o faltar. */
  url?: string;
}

export interface ColumnasGrilla {
  por_vehiculo: Fuente[];
  por_propietario: Fuente[];
  por_locatario: Fuente[];
}

export interface EstimadoVsConsumido {
  fuente: Fuente;
  estimadas: number;
  consumidas: number;
  /**
   * HU #13796: las estimadas son un mínimo (fuente por persona y algún vehículo sin personas registradas). Sin la propiedad,
   * el número es exacto.
   */
  minimo?: boolean;
}

export interface Grilla {
  id: string;
  nombre: string;
  estado: EstadoDiagnostico;
  /** Punto 5: nombre de negocio del estado del lote (opcional; sin él, `ESTADOS_LOTE`). */
  estado_etiqueta?: string | null;
  version: number;
  desde: number;
  columnas: ColumnasGrilla;
  avance: { vehiculos: number; terminados: number };
  vehiculos: FilaVehiculo[];
  /** Solo con estimado AL_FINALIZAR y el lote COMPLETADO o INCOMPLETO. */
  estimado_consultas?: EstimadoVsConsumido[];
  /** Punto 3: placas pegadas del lote; viaja en cada respuesta, como el avance. Sin la clave, 0. */
  total_pegadas?: number;
  /** Punto 3: ids de las placas pegadas, en cada respuesta. Cubre las que se pegan solo por tiempo (> 10 min sin cambio de celda),
   * que el sondeo incremental no reenvía. Sin la clave, se conserva el `pegada` de cada fila. */
  vehiculos_pegados?: string[];
  /** Punto 4 (provisional): modo del lote; en SIMPLE, «Crear trámite» pide el tipo. Sin la clave, se pregunta solo si la API lo exige. */
  modo?: ModoDiagnostico;
  /** HU #14563 B1: conteos de todo el lote (también con ?desde=). Sin la clave, las tarjetas que dependen de ellos se ocultan. */
  conteos?: ConteosGrilla;
  /** HU #14563 B2: metadatos del lote. Sin la clave, la cabecera los omite. */
  lote?: LoteGrilla;
}

export interface ConteosGrilla {
  vehiculos: number;
  terminados: number;
  con_error: number;
  con_deuda: number;
  bloqueados: number;
  listos_tramite: number;
}

export interface LoteGrilla {
  modo: "SIMPLE" | "CON_ANALISIS";
  /** Null en SIMPLE. */
  tipo_tramite: { codigo: string; nombre: string } | null;
  creado_en: string;
  es_express: boolean;
  usuario_creador: { id: string; nombre: string | null };
}

/** HU #14806 (contrato F#14800): conteo de celdas del lote por estado. total = realizadas + faltantes. */
export interface ConteoCeldas {
  total: number;
  /** COMPLETADO + ERROR + NA. */
  realizadas: number;
  /** PENDIENTE + EN_CURSO. */
  faltantes: number;
  pendientes: number;
  en_curso: number;
  completadas: number;
  error: number;
  na: number;
}

/** GET /diagnosticos/{id}/avance (HU #14805/#14806, contrato v2). */
export interface AvanceCeldas {
  estado: EstadoDiagnostico;
  /** true solo con el lote EN_PROCESO. */
  en_vivo: boolean;
  /** true con el lote COMPLETADO o INCOMPLETO. */
  terminado: boolean;
  /** null con el lote CREADO (sin lanzar). */
  celdas: ConteoCeldas | null;
  /**
   * Solo con `?estimado=true` y estimado_consultas = ANTES_DE_LANZAR en la copia de configuración del lote; en otro caso no
   * viene. `useAvanceCeldas` conserva el último recibido.
   */
  estimado?: EstimadoFuente[];
}

export interface PanelCerrado {
  id: string;
  estado: "INCOMPLETO";
  cerrado_en: string;
}

const ruta = (id: string, sufijo: string) => `/diagnosticos/${encodeURIComponent(id)}${sufijo}`;

/** GET /diagnosticos/{id}/grilla?desde=N: solo vehículos y celdas con versión mayor que N; estado, columnas y avance siempre. */
export function obtenerGrilla(id: string, desde: number, signal?: AbortSignal): Promise<Grilla> {
  return apiFetch<Grilla>(ruta(id, `/grilla?desde=${desde}`), { signal });
}

/**
 * GET /diagnosticos/{id}/avance: conteo de consultas del lote para el contador en vivo (HU #14806). Sin caché. El `estimado`
 * solo viene con `?estimado=true` (y estimado ANTES_DE_LANZAR): se pide en la primera lectura, no en cada sondeo.
 */
export function obtenerAvance(id: string, { estimado = false, signal }: { estimado?: boolean; signal?: AbortSignal } = {}): Promise<AvanceCeldas> {
  return apiFetch<AvanceCeldas>(ruta(id, estimado ? "/avance?estimado=true" : "/avance"), { signal, cache: "no-store" });
}

/** POST /diagnosticos/{id}/cerrar-panel: el lote terminado con errores pasa a INCOMPLETO. */
export function cerrarPanel(id: string): Promise<PanelCerrado> {
  return apiFetch<PanelCerrado>(ruta(id, "/cerrar-panel"), { method: "POST" });
}

/** POST /consultas/{cid}/reprocesar (HU #13746): la celda en ERROR vuelve a PENDIENTE y el lote a EN_PROCESO. */
export async function reprocesarConsulta(consultaId: string): Promise<void> {
  await apiFetch<unknown>(`/consultas/${encodeURIComponent(consultaId)}/reprocesar`, { method: "POST" });
}

/** Respuesta de los dos reintentos manuales (Punto 3): cuántas celdas volvieron a PENDIENTE. */
export interface ResultadoReintento {
  reencoladas: number;
}

/** Rutas de los reintentos manuales, aisladas aquí por si el backend cambia el nombre. */
export const rutaReintentarVehiculo = (id: string, vehiculoId: string) => ruta(id, `/vehiculos/${encodeURIComponent(vehiculoId)}/reintentar`);
export const rutaReintentarPegadas = (id: string) => ruta(id, "/reintentar-pegadas");

/** POST /diagnosticos/{id}/vehiculos/{vid}/reintentar: solo las celdas pegadas de la placa vuelven a PENDIENTE. */
export function reintentarVehiculo(id: string, vehiculoId: string): Promise<ResultadoReintento> {
  return apiFetch<ResultadoReintento>(rutaReintentarVehiculo(id, vehiculoId), { method: "POST" });
}

/** POST /diagnosticos/{id}/reintentar-pegadas: todas las celdas pegadas del lote vuelven a PENDIENTE. */
export function reintentarPegadas(id: string): Promise<ResultadoReintento> {
  return apiFetch<ResultadoReintento>(rutaReintentarPegadas(id), { method: "POST" });
}

/** «N consultas reenviadas» (singular con 1). */
export function mensajeReenviadas(reencoladas: number): string {
  const n = Number.isFinite(reencoladas) ? Math.max(0, Math.trunc(reencoladas)) : 0;
  if (n === 0) return "No había consultas pegadas para reenviar.";
  return n === 1 ? "1 consulta reenviada" : `${n} consultas reenviadas`;
}

/** Mensaje claro de un error de los reintentos manuales; cualquier otro, el de la API. */
export function mensajeReintento(error: unknown): string {
  if (error instanceof ApiError && error.status === 403) return "No tienes permiso para reintentar consultas.";
  return error instanceof Error && error.message ? error.message : "No se pudieron reintentar las consultas.";
}

const MENSAJES_CIERRE: Record<string, string> = {
  LOTE_NO_EN_PROCESO: "El lote ya no está en proceso: no hay panel que cerrar.",
  CELDAS_SIN_TERMINAR: "Todavía hay consultas pendientes o en curso. Espera a que terminen para cerrar el panel.",
  LOTE_SIN_ERRORES: "El lote no tiene consultas con error: se completa solo, sin cerrar el panel.",
  LOTE_MODIFICADO: "El lote cambió mientras cerrabas el panel. Ya ves su estado actual; vuelve a intentarlo si aún aplica.",
};

/** Mensaje claro de cada 409 de POST /cerrar-panel; cualquier otro error, el mensaje de la API. */
export function mensajeCierre(error: unknown): string {
  if (error instanceof ApiError && error.status === 409 && error.code && MENSAJES_CIERRE[error.code]) return MENSAJES_CIERRE[error.code];
  return error instanceof Error ? error.message : "No se pudo cerrar el panel.";
}

/** Mensaje claro de cada error de POST /consultas/{cid}/reprocesar. */
export function mensajeReproceso(error: unknown): string {
  if (error instanceof ApiError && error.status === 403) return "No tienes permiso para reprocesar consultas.";
  if (error instanceof ApiError && error.status === 409)
    return "Esta consulta ya no se puede reprocesar: ya no está en error o depende del RUNT del vehículo, que también falló. Reprocesa primero el RUNT.";
  return error instanceof Error ? error.message : "No se pudo reprocesar la consulta.";
}
