// Backoffice FLIT de Diagnóstico (HU #13802, F06-H5). Tipos y llamadas de los contratos de HU #13799 (lotes, grilla con el
// origen de cada celda) y HU #13800 (formulario y llenado manual), en contracts/openapi/diagnostico.v1.yaml, en snake_case.
// La compañía nunca sale de la sesión: toda llamada lleva `?empresa=` explícito y, sin una compañía elegida, no se llama.
// El origen manual de una celda solo se muestra en esta pantalla (Q5); la vista de la compañía no lo conoce.
import { ApiError, apiFetch } from "@/lib/api";
import { esEmpresaValida, type Fuente } from "@/lib/configuracion";
import { mensajeErrorFijo } from "@/lib/errores";
import type { EstadoDiagnostico } from "@/lib/diagnosticos/api";
import { BLOQUEADA_POR_RUNT, type CeldaGrilla, type EstadoCelda, type FilaVehiculo, type Grilla } from "@/lib/tablero/api";
import type { CargadorDetalle, ConsultaPersona, DetalleCelda } from "@/lib/tablero/detalle";
import type { SaneamientoFilaBackoffice } from "@/lib/backoffice/saneamientos";

export type OrigenCelda = "API" | "MANUAL";

export interface CeldaGrillaBackoffice extends CeldaGrilla {
  /** API, MANUAL o null (sin dato). La reutilizada del mismo día es API con `reutilizada=true`. */
  origen: OrigenCelda | null;
  /** Solo con origen MANUAL. */
  usuario_manual_id: string | null;
}

export interface FilaVehiculoBackoffice extends Omit<FilaVehiculo, "celdas" | "saneamiento"> {
  celdas: CeldaGrillaBackoffice[];
  /** Saneamiento de la fila en el backoffice (plan §6.1): estado e id para enlazar a la gestión, sin elegibilidad. */
  saneamiento?: SaneamientoFilaBackoffice | null;
}

export interface GrillaBackoffice extends Omit<Grilla, "vehiculos"> {
  empresa: string;
  vehiculos: FilaVehiculoBackoffice[];
}

export interface DiagnosticoBackoffice {
  id: string;
  nombre: string;
  estado: EstadoDiagnostico;
  /** Punto 5: nombre de negocio del estado (opcional; sin él, `ESTADOS_LOTE`). */
  estado_etiqueta?: string | null;
  creado_en: string;
  vehiculos: number;
  celdas_en_error: number;
  /** HU #14563 (B3): modo del lote. */
  modo?: "SIMPLE" | "CON_ANALISIS";
  /** HU #14563 (B3): null en SIMPLE; nombre del catálogo o el código. */
  tipo_tramite?: { codigo: string; nombre: string } | null;
  /** HU #14563 (B3). */
  es_express?: boolean;
}

export interface ListaDiagnosticosBackoffice {
  empresa: string;
  pagina: number;
  tamano: number;
  total: number;
  diagnosticos: DiagnosticoBackoffice[];
}

export interface FiltrosLotes {
  /** Sin estado: todos. */
  estado?: EstadoDiagnostico | null;
  /** true: solo lotes con alguna celda en ERROR; sin el filtro, todos. */
  conErrores?: boolean;
  pagina?: number;
  tamano?: number;
}

export type MotivoNoManual = "FUENTE_NO_ADMITE_MANUAL" | "CELDA_NO_EN_ERROR" | "CELDA_BLOQUEADA_POR_RUNT" | "SIN_PERSONAS_EN_ERROR";

export interface PersonaEnError {
  persona_id: string;
  orden: number;
  rol: "PROPIETARIO" | "LOCATARIO";
  tipo_documento: string;
  /** «****» más los cuatro últimos caracteres; se muestra tal cual llega. */
  documento_enmascarado: string;
  declarado_por_cliente: boolean;
  /** Define el esquema del resultado de la persona. */
  consulta: ConsultaPersona;
  tipo_error: string | null;
}

export interface FormularioManual {
  id: string;
  diagnostico_id: string;
  vehiculo_id: string;
  fuente: Fuente;
  estado: EstadoCelda;
  tipo_error: string | null;
  /** Versión de la celda: va en el PUT. */
  version: number;
  admite_manual: boolean;
  motivo: MotivoNoManual | null;
  /** null en las fuentes del vehículo; en las de persona, SOLO las personas en ERROR, por orden. */
  personas: PersonaEnError[] | null;
}

export type CuerpoLlenado =
  | { version: number; resultado: Record<string, unknown> }
  | { version: number; personas: { persona_id: string; resultado: Record<string, unknown> }[] };

export interface RespuestaLlenado {
  id: string;
  diagnostico_id: string;
  vehiculo_id: string;
  fuente: Fuente;
  estado: "COMPLETADO";
  origen: "MANUAL";
  usuario_manual_id: string;
  dato_obtenido_en: string;
  /** Nueva versión del tablero. */
  version: number;
  estado_lote: EstadoDiagnostico;
}

/** Se pidió una llamada del backoffice sin una compañía válida: no sale ninguna petición. */
export class EmpresaNoElegida extends Error {
  constructor() {
    super("Elige una compañía antes de consultar el backoffice.");
    this.name = "EmpresaNoElegida";
  }
}

/**
 * AP-8 (security-fase3 SF-6): texto para el usuario de un error del backoffice. Nunca el `message` de un ApiError ni de
 * un Error cualquiera: delega en el traductor común `mensajeErrorFijo` (AP-9, `@/lib/errores`). EmpresaNoElegida
 * conserva su mensaje: es un error propio del front con texto fijo.
 */
export function mensajeErrorBackoffice(error: unknown, respaldo: string, porCodigo: Readonly<Record<string, string>> = {}): string {
  if (error instanceof EmpresaNoElegida) return error.message;
  return mensajeErrorFijo(error, respaldo, porCodigo);
}

/** `?empresa=` (y el resto de la consulta) o EmpresaNoElegida, antes de cualquier petición. */
function consulta(empresa: string, extra: Record<string, string | number | undefined> = {}): string {
  const id = empresa.trim();
  if (!esEmpresaValida(id)) throw new EmpresaNoElegida();
  const params = new URLSearchParams({ empresa: id });
  for (const [clave, valor] of Object.entries(extra)) if (valor !== undefined) params.set(clave, String(valor));
  return params.toString();
}

const BASE = "/backoffice";
const seg = encodeURIComponent;

/** GET /backoffice/diagnosticos?empresa=&estado=&con_errores=&pagina=&tamano= (orden creado_en desc). */
export async function listarLotesBackoffice(empresa: string, filtros: FiltrosLotes = {}, signal?: AbortSignal): Promise<ListaDiagnosticosBackoffice> {
  const q = consulta(empresa, {
    estado: filtros.estado ?? undefined,
    con_errores: filtros.conErrores ? "true" : undefined,
    pagina: filtros.pagina ?? 1,
    tamano: filtros.tamano,
  });
  return apiFetch<ListaDiagnosticosBackoffice>(`${BASE}/diagnosticos?${q}`, { signal });
}

/** GET /backoffice/diagnosticos/{id}/grilla?empresa=&desde=: misma semántica incremental que la grilla de la compañía. */
export async function obtenerGrillaBackoffice(
  id: string,
  empresa: string,
  desde: number,
  signal?: AbortSignal,
  cache?: RequestCache,
): Promise<GrillaBackoffice> {
  const q = consulta(empresa, { desde });
  return apiFetch<GrillaBackoffice>(`${BASE}/diagnosticos/${seg(id)}/grilla?${q}`, { signal, cache });
}

/** Detalle de una celda del backoffice con su origen (solo el backoffice lo muestra, Q5). */
export type DetalleCeldaBackoffice = DetalleCelda & { origen: OrigenCelda | null };

/** Página del detalle del backoffice (HU #14087), que el semáforo abre en una pestaña nueva, con la compañía en ?empresa=. */
export function rutaDetalleBackoffice(id: string, vehiculoId: string, fuente: Fuente, empresa: string): string {
  return `${BASE}/diagnosticos/${seg(id)}/vehiculos/${seg(vehiculoId)}/consultas/${seg(fuente)}?${new URLSearchParams({ empresa })}`;
}

/**
 * Cargador del detalle del backoffice: el backoffice no tiene ruta de detalle de celda, así que lo arma con la celda de su
 * grilla (GET /backoffice/diagnosticos/{id}/grilla?empresa=&desde=0): estado, error, fecha, origen, identificador del vehículo
 * y nombre del lote, sin resultado. 404 si la celda no está en la grilla.
 */
export function cargadorDetalleBackoffice(empresa: string): CargadorDetalle {
  return async (loteId, vehiculoId, fuente, signal): Promise<DetalleCeldaBackoffice> => {
    // HU #14562 (seguridad M2, D19): la lectura del detalle no se guarda en la caché del navegador.
    const grilla = await obtenerGrillaBackoffice(loteId, empresa, 0, signal, "no-store");
    const v = grilla.vehiculos.find((x) => x.id === vehiculoId);
    const c = v?.celdas.find((x) => x.fuente === fuente);
    if (!v || !c) throw new ApiError(404, "No se encontró la celda.", "NO_ENCONTRADO");
    return {
      id: c.id,
      vehiculo_id: v.id,
      identificador: v.identificador,
      nombre_diagnostico: grilla.nombre,
      fuente: c.fuente,
      estado: c.estado,
      motivo_na: c.motivo_na,
      tipo_error: c.tipo_error,
      dato_obtenido_en: c.dato_obtenido_en,
      reutilizada: c.reutilizada,
      resultado: null,
      personas: null,
      origen: c.origen ?? null,
    };
  };
}

/** GET /backoffice/consultas/{cid}/manual?empresa=: versión, si admite el llenado y las personas en error. */
export async function obtenerFormularioManual(consultaId: string, empresa: string, signal?: AbortSignal): Promise<FormularioManual> {
  const q = consulta(empresa);
  return apiFetch<FormularioManual>(`${BASE}/consultas/${seg(consultaId)}/manual?${q}`, { signal });
}

/** PUT /backoffice/consultas/{cid}/manual?empresa=: la celda pasa a COMPLETADO con origen MANUAL. */
export async function llenarConsultaManual(consultaId: string, empresa: string, cuerpo: CuerpoLlenado): Promise<RespuestaLlenado> {
  const q = consulta(empresa);
  return apiFetch<RespuestaLlenado>(`${BASE}/consultas/${seg(consultaId)}/manual?${q}`, { method: "PUT", body: cuerpo });
}

/** Fuentes que el backoffice puede llenar a mano: todas menos RUNT (Q3) e impuesto departamental (R-9). */
export const FUENTES_LLENABLES: ReadonlySet<Fuente> = new Set<Fuente>([
  "SIMIT_VEHICULO",
  "AVALUO",
  "RUNT_PROPIETARIO",
  "RUNT_LOCATARIO",
  "SIMIT_PROPIETARIO",
  "SIMIT_LOCATARIO",
]);

/** «Llenar a mano» se ofrece en una celda en ERROR, no bloqueada por el RUNT, de una fuente llenable. La API lo revalida. */
export function esLlenable(celda: CeldaGrilla): boolean {
  return celda.estado === "ERROR" && celda.tipo_error !== BLOQUEADA_POR_RUNT && FUENTES_LLENABLES.has(celda.fuente);
}

export interface ErrorLlenado {
  /** CAMPO: va junto al campo `campo`; AVISO: aviso general del formulario. */
  tipo: "CAMPO" | "AVISO";
  campo?: string;
  mensaje: string;
  /** La celda cambió (409): hay que volver a leer la grilla. */
  recargarGrilla: boolean;
}

const AVISOS_409: Record<string, string> = {
  CELDA_MODIFICADA: "La celda cambió mientras la llenabas (por ejemplo, por un reproceso). La grilla se vuelve a leer; ábrela de nuevo si sigue en error.",
  CELDA_NO_EN_ERROR: "Esta celda ya no está en error: no se puede llenar a mano.",
  CELDA_BLOQUEADA_POR_RUNT: "Esta celda depende del RUNT del vehículo, que también falló: no se llena a mano.",
};

/** AP-8 (SF-6): textos fijos de los 422 por campo del PUT manual (los dos `code` del contrato que traen `campo`). */
const CAMPOS_422: Record<string, string> = {
  RESULTADO_INVALIDO: "Revisa este dato: no cumple lo que pide esta fuente.",
  PERSONA_NO_EN_ERROR: "Esta persona ya no está en error: no se llena a mano.",
};

/** AP-8 (SF-6): un 409 con un `code` fuera de AVISOS_409 también es «la celda cambió»; nunca el mensaje de la API. */
const AVISO_409_GENERICO = "La celda cambió mientras la llenabas. La grilla se vuelve a leer; ábrela de nuevo si sigue en error.";

/** 422 con campo → junto al campo; 409, 403, 404 y el resto → aviso del formulario, siempre con texto fijo. Nada cambia. */
export function traducirErrorLlenado(error: unknown): ErrorLlenado {
  if (error instanceof ApiError) {
    if (error.status === 422 && error.campo && error.code && Object.prototype.hasOwnProperty.call(CAMPOS_422, error.code))
      return { tipo: "CAMPO", campo: error.campo, mensaje: CAMPOS_422[error.code], recargarGrilla: false };
    if (error.status === 409)
      return { tipo: "AVISO", mensaje: (error.code && AVISOS_409[error.code]) || AVISO_409_GENERICO, recargarGrilla: true };
    if (error.status === 422 && error.code === "FUENTE_NO_ADMITE_MANUAL")
      return { tipo: "AVISO", mensaje: "Esta fuente no se llena a mano.", recargarGrilla: false };
    if (error.status === 403) return { tipo: "AVISO", mensaje: "No tienes permiso para llenar consultas a mano.", recargarGrilla: false };
    if (error.status === 404) return { tipo: "AVISO", mensaje: "La consulta no existe en esta compañía.", recargarGrilla: true };
  }
  return { tipo: "AVISO", mensaje: mensajeErrorBackoffice(error, "No se pudo llenar la consulta. Intenta de nuevo en un momento."), recargarGrilla: false };
}

const RESUELTA = (c: CeldaGrilla) => c.estado === "COMPLETADO" || c.estado === "NA";

/** Pone la respuesta del PUT en la grilla en memoria: la celda queda verde con origen MANUAL y el lote con su nuevo estado. */
export function aplicarLlenado(grilla: GrillaBackoffice, respuesta: RespuestaLlenado): GrillaBackoffice {
  const vehiculos = grilla.vehiculos.map((v) => {
    if (!v.celdas.some((c) => c.id === respuesta.id)) return v;
    const celdas = v.celdas.map((c) =>
      c.id === respuesta.id
        ? {
            ...c,
            estado: respuesta.estado,
            tipo_error: null,
            motivo_na: null,
            reutilizada: false,
            dato_obtenido_en: respuesta.dato_obtenido_en,
            version: respuesta.version,
            origen: respuesta.origen,
            usuario_manual_id: respuesta.usuario_manual_id,
          }
        : c,
    );
    return { ...v, celdas, terminado: celdas.every(RESUELTA) };
  });
  return {
    ...grilla,
    estado: respuesta.estado_lote,
    vehiculos,
    avance: { ...grilla.avance, terminados: vehiculos.filter((v) => v.terminado).length },
  };
}

/**
 * Versión del dictamen en la auditoría del backoffice (HU #14562 · AC47, B7, D6/D7). Tipada contra diseno.md §B7 y
 * ADR-0086 mientras el OpenAPI no publica `…/dictamen/versiones`; lo que puede no llegar va opcional o nulo.
 */
export interface AlertamientoVersion {
  codigo: string;
  texto: string;
  efecto: string;
  fuente: string;
  /** Lo que hizo el ajuste con este alertamiento; null en los heredados o automáticos. */
  ajuste?: "AGREGADO" | "EDITADO" | null;
}

export interface VersionDictamen {
  version: number;
  veredicto: "VIABLE" | "BLOQUEADO";
  origen: "AUTOMATICO" | "AJUSTE_FLIT";
  /** Quién ajustó (el nombre lo resuelve Identidad); null en las automáticas o si Identidad no respondió. */
  usuario?: { id: string; nombre: string | null } | null;
  motivo?: string | null;
  en: string;
  /** D7: el ajuste quedó superado por un recálculo automático posterior. */
  superado_por_recalculo?: boolean;
  alertamientos: AlertamientoVersion[];
  /** Calculados contra la versión anterior. */
  eliminados?: AlertamientoVersion[];
}

/** GET /backoffice/diagnosticos/{id}/vehiculos/{vid}/dictamen/versiones?empresa= (solo backoffice). Acepta lista o `{ versiones }`. */
/** Feature B (oleada 5) — GET …/dictamen/versiones/pdf?empresa=: las versiones del dictamen en PDF. Lanza si falta la compañía. */
export function rutaVersionesDictamenPdf(id: string, vehiculoId: string, empresa: string): string {
  return `${BASE}/diagnosticos/${seg(id)}/vehiculos/${seg(vehiculoId)}/dictamen/versiones/pdf?${consulta(empresa, {})}`;
}

/** Feature B (oleada 5) — GET …/consultas/{fuente}/auditoria/pdf?empresa=: la «Auditoría de consulta» de una celda (backoffice). */
export function rutaAuditoriaCeldaPdfBackoffice(id: string, vehiculoId: string, fuente: string, empresa: string): string {
  return `${BASE}/diagnosticos/${seg(id)}/vehiculos/${seg(vehiculoId)}/consultas/${seg(fuente)}/auditoria/pdf?${consulta(empresa, {})}`;
}

export async function obtenerVersionesDictamen(id: string, vehiculoId: string, empresa: string, signal?: AbortSignal): Promise<VersionDictamen[]> {
  const q = consulta(empresa, {});
  const r = await apiFetch<VersionDictamen[] | { versiones: VersionDictamen[] }>(
    `${BASE}/diagnosticos/${seg(id)}/vehiculos/${seg(vehiculoId)}/dictamen/versiones?${q}`,
    { signal },
  );
  const lista = Array.isArray(r) ? r : (r?.versiones ?? []);
  return [...lista].sort((a, b) => b.version - a.version);
}
