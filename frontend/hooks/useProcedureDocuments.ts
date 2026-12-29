'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { tramitesClient } from '@/lib/api/tramites-client';
import { useRevalidateOnFocus } from './useRevalidateOnFocus';
import {
  MENSAJE_ARCHIVO_NO_LEGIBLE,
  copiarArchivoEnMemoria,
  esLecturaDeArchivoDenegada,
} from '@/lib/tramites/archivo-en-memoria';
import { CODIGO_ADJUNTO_BLOQUEADO_FLITO, mensajeErrorAdjunto } from '@/lib/tramites/flito';
import { soloVigentes } from '@/lib/documents/vigencia';
import { esTipoDocumentoMultiple } from '@/lib/tramites/documentos-multiples';
import { catalogDocumentTitle } from '@/lib/tramites/document-labels';
import { esMotivoRequerido, useMotivoDocumento } from '@/components/operacion/use-motivo-documento';
import type {
  AttachmentOcrReason,
  AttachmentOcrVerdict,
  ChecklistView,
  DocumentOcrResult,
  ProcedureAttachment,
} from '@/lib/api/types/procedure-runtime';

// ── OCR de documentos ────────────────────────────────────────────────
/**
 * HU #12034 — QUÉ documentos pasan por OCR lo dice el backend, no esta capa.
 *
 * Antes había aquí un `OCR_TIPOS` indexado por modalidad que se mantenía a mano. Duplicaba lo que ya
 * sabe la base —`procedure_document_requirements` cruzado con el `entryMode` del tipo de trámite— y el
 * cargue masivo ya lo intersectaba con los documentos visibles del checklist, así que era un filtro
 * redundante sobre el que sí funciona. Su coste era real: si alguien asignaba un documento a un trámite
 * de la modalidad «equivocada», el análisis no corría y **no aparecía ningún error en ninguna parte**.
 *
 * Ahora el prompt y su disponibilidad se resuelven por el CÓDIGO del documento, que es como funcionaba
 * el backend desde el principio (`DocumentOcrPrompts.PromptFor(tipo)`). Asignar el documento a un
 * trámite basta; no hay una segunda lista que actualizar.
 */
let tiposOcrPromesa: Promise<ReadonlySet<string> | null> | null = null;

/**
 * Los tipos con OCR, cacheados en el módulo: se piden una sola vez por sesión de navegador.
 * Devuelve `null` si no se pudieron averiguar — ver `esTipoOcr` para qué se hace con ese null.
 */
export function cargarTiposOcr(): Promise<ReadonlySet<string> | null> {
  // El `Promise.resolve().then` no es adorno: convierte en rechazo cualquier excepción SÍNCRONA del
  // cliente (por ejemplo si el método no existiera). Sin él, `cargarTiposOcr` lanzaría en vez de
  // devolver null y tumbaría la subida entera — justo lo contrario de lo que promete esta función.
  tiposOcrPromesa ??= Promise.resolve()
    .then(() => tramitesClient.listOcrTipos())
    .then((tipos) => new Set(tipos.map((t) => t.toLowerCase())) as ReadonlySet<string>)
    .catch(() => {
      // No se cachea el fallo: la siguiente subida vuelve a intentarlo.
      tiposOcrPromesa = null;
      return null;
    });
  return tiposOcrPromesa;
}

/** Solo para tests: olvida la lista cacheada. */
export function resetTiposOcrCache(): void {
  tiposOcrPromesa = null;
}

/**
 * ¿Este tipo pasa por OCR? Con `tipos` en `null` —no se pudo consultar el backend— responde que SÍ, a
 * propósito: el análisis se intenta, y si el tipo no tuviera prompt el backend lo rechaza y el fallo se
 * traga sin bloquear la carga. Se falla ABIERTO porque el defecto que esta HU cierra es justamente el
 * contrario: que un documento con OCR se subiera en silencio sin analizar.
 */
export function esTipoOcr(tipos: ReadonlySet<string> | null, tipo: string): boolean {
  return tipos === null || tipos.has(tipo.toLowerCase());
}

/**
 * HU #10975 — tipos cuyo JSON de OCR se PERSISTE en `field_values` además de analizarse.
 * Es un subconjunto de los tipos con OCR: factura/aduana/impronta se analizan para validar el
 * documento, pero no alimentan ningún certificado. La whitelist real (y la regla de precedencia frente
 * al RUNT) vive en el backend; esto solo evita mandar peticiones que se descartarían.
 */
export const OCR_TIPOS_PERSISTIBLES: readonly string[] = [
  'soat',
  'rtm',
  // HU #12776 — la fecha de expedición del certificado alimenta la alerta de vigencia (>30 días).
  // Sin persistirla, el backend nunca la tiene y la señal se queda en `indeterminada` para siempre.
  'camara_comercio_vendedor',
  'camara_comercio_comprador',
  'camara_comercio_locatario',
];

/** Límite del OCR (10 MB, el del endpoint). Archivos mayores (≤20 MB) se suben sin analizar. */
export const OCR_MAX_BYTES = 10 * 1024 * 1024;

/** Estado OCR por tipo que consume la UI del checklist. */
export type OcrStatus = 'verified' | 'rejected' | 'skipped';

export interface OcrUiResult {
  status: OcrStatus;
  /** Motivo del rechazo, o nota del salto de análisis (skipped). */
  motivo?: string;
  /** JSON extraído (para el resumen por tipo). null cuando no hubo análisis. */
  data: Record<string, unknown> | null;
}

export interface OcrEvaluation {
  rechazado: boolean;
  motivo?: string;
  /**
   * Bug #14559 — código cerrado del motivo del rechazo: es lo único que se persiste en el adjunto.
   * El `motivo` puede llevar texto libre del modelo o VINs y nunca sale del navegador (Ley 1581).
   */
  codigo?: AttachmentOcrReason;
}

function pickString(v: unknown): string {
  return typeof v === 'string' ? v : '';
}

/** Normaliza un VIN/serial para comparar: sólo alfanuméricos, mayúsculas. */
export function normalizeVin(value: string | null | undefined): string {
  return (value ?? '').replace(/[^a-z0-9]/gi, '').toUpperCase();
}

/**
 * Un documento puede amparar VARIOS vehículos: una declaración de importación cubre el lote entero
 * que entró en el contenedor, y el OCR devuelve los VIN separados por comas en un solo campo. Por eso
 * el cruce es por pertenencia y no por igualdad — comparar la cadena completa rechazaría una
 * declaración legítima sólo por traer a los otros 49 vehículos del lote.
 *
 * No se parte por espacios a propósito: `normalizeVin` ya los ignora dentro de un VIN ("VIN 123").
 */
const SEPARADOR_VINS = /[,;/\n]+/;

export function vinsDelDocumento(value: string): string[] {
  return value
    .split(SEPARADOR_VINS)
    .map((v) => normalizeVin(v))
    .filter(Boolean);
}

/** Cuántos VIN se muestran antes de resumir el resto. Un lote de 50 hace ilegible el mensaje. */
const MAX_VINS_VISIBLES = 2;

/** Deja el listado de VIN en algo legible: los primeros y un contador del resto. */
export function resumirVins(value: string): string {
  const vins = value.split(SEPARADOR_VINS).map((v) => v.trim()).filter(Boolean);
  if (vins.length <= MAX_VINS_VISIBLES) return value;
  const resto = vins.length - MAX_VINS_VISIBLES;
  return `${vins.slice(0, MAX_VINS_VISIBLES).join(', ')} y ${resto} más`;
}

/** Motivo del rechazo por tipo, usando lo que el propio OCR haya explicado. */
function motivoDeTipo(data: Record<string, unknown>): string {
  const base = 'El documento no pasó la validación de tipo';
  const nota = pickString(data.observaciones).trim();
  if (nota) return `${base}: ${nota.length > 200 ? `${nota.slice(0, 200)}…` : nota}`;
  const identificado = pickString(data.tipo_documento).trim();
  if (identificado && identificado !== 'otro') {
    return `${base}: el análisis lo identificó como «${identificado.replace(/_/g, ' ')}».`;
  }
  return `${base}: no se reconoció como el documento esperado.`;
}

/**
 * Aplica las validaciones del frontend sobre el JSON del OCR: `ok` de la API (si viene en falso),
 * validez de tipo (`es_factura_valida` / `es_valido`) y cruce del VIN del documento
 * (`vehiculo_vin` o `vehiculo_chasis`) con el VIN del trámite.
 */
export function evaluateOcr(
  data: Record<string, unknown> | null,
  instanceVin: string | null,
  apiOk?: boolean,
): OcrEvaluation {
  if (apiOk === false) {
    if (data) {
      const validez = data.es_factura_valida ?? data.es_valido;
      if (validez === false) {
        return { rechazado: true, motivo: motivoDeTipo(data), codigo: 'tipo_invalido' };
      }
    }
    return { rechazado: true, motivo: 'El análisis no confirmó el documento.', codigo: 'no_confirmado' };
  }
  if (!data) {
    return { rechazado: true, motivo: 'No se pudieron leer los datos del documento.', codigo: 'ilegible' };
  }
  const validez = data.es_factura_valida ?? data.es_valido;
  if (validez === false) {
    return { rechazado: true, motivo: motivoDeTipo(data), codigo: 'tipo_invalido' };
  }
  const docVin = pickString(data.vehiculo_vin) || pickString(data.vehiculo_chasis);
  const tramite = normalizeVin(instanceVin);
  const documento = vinsDelDocumento(docVin);
  if (tramite && documento.length > 0 && !documento.includes(tramite)) {
    return {
      rechazado: true,
      motivo: `El VIN del documento (${resumirVins(docVin)}) no coincide con el del trámite.`,
      codigo: 'vin_mismatch',
    };
  }
  return { rechazado: false };
}

/** Convierte el PDF recortado (base64) del OCR en un File para subir en vez del original. */
export function base64ToPdfFile(base64: string, originalName: string): File {
  const binary = atob(base64);
  const bytes = new Uint8Array(binary.length);
  for (let i = 0; i < binary.length; i++) bytes[i] = binary.charCodeAt(i);
  const name = originalName.toLowerCase().endsWith('.pdf')
    ? originalName
    : `${originalName.replace(/\.[^.]+$/, '')}.pdf`;
  return new File([bytes], name, { type: 'application/pdf' });
}

// ── Hook ─────────────────────────────────────────────────────────────

export interface ProcedureDocumentsState {
  checklist: ChecklistView | null;
  attachments: ProcedureAttachment[];
  loading: boolean;
  /**
   * Tipos con subida en curso (varios en paralelo). Feature #11066 — evidencia por documento
   * aunque el operador lance otra carga de inmediato.
   */
  uploadingTipos: ReadonlySet<string>;
  /** tipos con OCR en curso (varios en paralelo). */
  analyzingTipos: ReadonlySet<string>;
  /** id del adjunto en proceso de borrado (null = ninguno). */
  deletingId: string | null;
  /**
   * Resultado OCR por tipo (verificado / rechazado / no analizado). Bug #14559 — se rehidrata desde
   * `ocrStatus`/`ocrReason` de los adjuntos en cada refresh; lo calculado en sesión (con `data` y el
   * motivo detallado) gana sobre lo derivado del servidor.
   */
  ocrResults: Record<string, OcrUiResult>;
  error: string | null;
}

const INITIAL_STATE: ProcedureDocumentsState = {
  checklist: null,
  attachments: [],
  loading: false,
  uploadingTipos: new Set(),
  analyzingTipos: new Set(),
  deletingId: null,
  ocrResults: {},
  error: null,
};

function withTipoInSet(set: ReadonlySet<string>, tipo: string): Set<string> {
  const next = new Set(set);
  next.add(tipo);
  return next;
}

function withoutTipoInSet(set: ReadonlySet<string>, tipo: string): Set<string> {
  const next = new Set(set);
  next.delete(tipo);
  return next;
}

function withoutOcrForTipo(
  ocrResults: Record<string, OcrUiResult>,
  tipo: string,
): Record<string, OcrUiResult> {
  const needle = tipo.toLowerCase();
  const next = { ...ocrResults };
  for (const key of Object.keys(next)) {
    if (key.toLowerCase() === needle) delete next[key];
  }
  return next;
}

export function ocrResultForTipo(
  ocrResults: Record<string, OcrUiResult>,
  tipo: string,
): OcrUiResult | undefined {
  if (ocrResults[tipo]) return ocrResults[tipo];
  const needle = tipo.toLowerCase();
  return Object.entries(ocrResults).find(([key]) => key.toLowerCase() === needle)?.[1];
}

// ── Bug #14559 — veredicto OCR persistido en el adjunto ─────────────

const MOTIVO_ANALISIS_FALLIDO =
  'No se pudo analizar el documento automáticamente: se subió sin verificar.';
const MOTIVO_EXCEDE_TAMANO = 'Archivo mayor a 10 MB: subido sin análisis automático.';

/**
 * Texto fijo por código de motivo, para cuando el veredicto se rehidrata del servidor (ahí no hay
 * `data` ni el motivo detallado de la sesión). El de VIN contiene «VIN» a propósito: el panel decide
 * su copy con `/VIN/i`.
 */
export const OCR_REASON_TEXTO: Readonly<Record<AttachmentOcrReason, string>> = {
  vin_mismatch: 'El VIN del documento no coincide con el del trámite.',
  tipo_invalido: 'El documento no pasó la validación de tipo.',
  no_confirmado: 'El análisis no confirmó el documento.',
  ilegible: 'No se pudieron leer los datos del documento.',
  excede_tamano: MOTIVO_EXCEDE_TAMANO,
  analisis_fallido: MOTIVO_ANALISIS_FALLIDO,
};

const OCR_STATUSES: ReadonlySet<string> = new Set<OcrStatus>(['verified', 'rejected', 'skipped']);

function esOcrStatus(v: unknown): v is OcrStatus {
  return typeof v === 'string' && OCR_STATUSES.has(v);
}

function textoDeMotivo(reason: string | null | undefined): string | undefined {
  if (!reason || !Object.prototype.hasOwnProperty.call(OCR_REASON_TEXTO, reason)) return undefined;
  return OCR_REASON_TEXTO[reason as AttachmentOcrReason];
}

/**
 * Veredicto OCR por tipo a partir de los adjuntos del servidor. Por tipo manda el adjunto más reciente
 * (`uploadedAt`): en los tipos que reemplazan hay uno solo y en los múltiples (`otro`,
 * `anexos_generales`) gana el último, igual que en sesión. Sin `ocrStatus` (adjunto previo al fix, sin
 * OCR o generado) no hay entrada y la casilla se sigue viendo «Cargado». Clave = `tipo` en minúsculas.
 */
export function deriveOcrFromAttachments(
  attachments: readonly ProcedureAttachment[],
): Record<string, OcrUiResult> {
  const masReciente = new Map<string, ProcedureAttachment>();
  // Bug #14604 — una versión anterior (reemplazada) no aporta veredicto a la casilla.
  for (const att of soloVigentes(attachments)) {
    const key = att.tipo.toLowerCase();
    const previo = masReciente.get(key);
    if (!previo || Date.parse(att.uploadedAt) > Date.parse(previo.uploadedAt)) {
      masReciente.set(key, att);
    }
  }
  const out: Record<string, OcrUiResult> = {};
  for (const [key, att] of masReciente) {
    if (!esOcrStatus(att.ocrStatus)) continue;
    const motivo = att.ocrStatus === 'verified' ? undefined : textoDeMotivo(att.ocrReason);
    out[key] = motivo
      ? { status: att.ocrStatus, motivo, data: null }
      : { status: att.ocrStatus, data: null };
  }
  return out;
}

/** Une lo derivado del servidor con lo de la sesión: la sesión gana (sin distinguir mayúsculas). */
function mergeOcrResults(
  derivado: Record<string, OcrUiResult>,
  sesion: Record<string, OcrUiResult>,
): Record<string, OcrUiResult> {
  let base = derivado;
  for (const key of Object.keys(sesion)) base = withoutOcrForTipo(base, key);
  return { ...base, ...sesion };
}

export interface UseProcedureDocumentsOptions {
  /** Modalidad del trámite: decide qué tipos pasan por OCR. */
  tenantId?: string;
}

/**
 * Carga el checklist guiado por la tipología + los adjuntos de la instancia,
 * y expone subir/borrar/refrescar. En los tipos con OCR, analiza el documento
 * ANTES de subirlo a S3: valida tipo y VIN, recorta PDFs multi-documento. Un rechazo del
 * OCR no bloquea el cargue en ninguna modalidad: el documento se sube igual y el rechazo
 * queda marcado en la UI (ocrResults[tipo].status = 'rejected').
 * `instanceId` null deja el hook inerte (la instancia draft aún no existe).
 *
 * HU #15271 — si quien usa el asistente es Super Admin, reemplazar o borrar pide antes el motivo: hay
 * que pintar `dialogoMotivo`. Cancelar no analiza, no sube y no borra nada.
 */
export function useProcedureDocuments(
  instanceId: string | null,
  // Sin default hardcodeado de tenant: lo resuelve `tenantHeader` (tenant activo del `?t=` → JWT).
  { tenantId }: UseProcedureDocumentsOptions = {},
) {
  const [state, setState] = useState<ProcedureDocumentsState>(INITIAL_STATE);
  const { exigeMotivo, pedirMotivo, dialogoMotivo } = useMotivoDocumento();
  const checklistRef = useRef<ChecklistView | null>(state.checklist);

  // VIN del trámite (de field_values) para el cruce con el documento leído por OCR. Se lee una vez por
  // instancia; en la modalidad VIN-first el paso de documentos viene después de consultar/persistir el VIN.
  const vinRef = useRef<string | null>(null);

  // Marca de refresco en vuelo: al volver a la pestaña pueden llegar `focus` y `visibilitychange`
  // casi a la vez, y sin esto se pedirían dos checklists para la misma vuelta.
  const refrescandoRef = useRef(false);

  // HU #13266 (AC3) — adjuntos vigentes a mano para `remove`: el 409 `adjunto_protegido` solo se
  // traduce como «lo cargó FLITO» si el adjunto que se intentó borrar tiene `provider = flito`.
  const attachmentsRef = useRef<ProcedureAttachment[]>(state.attachments);
  useEffect(() => {
    attachmentsRef.current = state.attachments;
  }, [state.attachments]);
  useEffect(() => {
    checklistRef.current = state.checklist;
  }, [state.checklist]);

  const nombreDocumento = useCallback((tipo: string) => {
    const item = checklistRef.current?.items.find(
      (i) => (i.docTipo ?? i.key).toLowerCase() === tipo.toLowerCase(),
    );
    return catalogDocumentTitle(tipo, item?.label);
  }, []);

  /**
   * Relee checklist y adjuntos.
   *
   * En segundo plano (`background`) NO toca `loading` ni `error`: se dispara sola al recuperar el
   * foco, y poner la vista en «cargando» o pintar un error mientras el gestor está capturando sería
   * peor que el dato viejo que viene a corregir. Si falla, se conserva lo que ya está en pantalla.
   */
  const refresh = useCallback(
    async (opts?: { background?: boolean }) => {
      if (!instanceId) return;
      if (refrescandoRef.current) return;
      refrescandoRef.current = true;
      if (!opts?.background) setState((s) => ({ ...s, loading: true, error: null }));
      try {
        const [checklist, attachments] = await Promise.all([
          tramitesClient.getChecklist(instanceId, tenantId),
          tramitesClient.getAttachments(instanceId, tenantId),
        ]);
        setState((s) => ({
          ...s,
          checklist,
          // Bug #14604 — la casilla solo ve los vigentes; las versiones anteriores no cuentan.
          attachments: soloVigentes(attachments),
          ocrResults: mergeOcrResults(deriveOcrFromAttachments(attachments), s.ocrResults),
          loading: false,
        }));
      } catch (err) {
        if (opts?.background) return;
        setState((s) => ({
          ...s,
          loading: false,
          error:
            err instanceof Error
              ? err.message
              : 'Error al cargar los documentos',
        }));
      } finally {
        refrescandoRef.current = false;
      }
    },
    [instanceId, tenantId],
  );

  useEffect(() => {
    void refresh();
  }, [refresh]);

  // Un documento dado de alta en Documental mientras esta pantalla estaba abierta no llegaba hasta
  // reabrir el trámite: sin casilla donde cargarlo y sin frenar el paso. Al volver a la pestaña se
  // relee el checklist, que es donde el servidor ya declara el requisito nuevo.
  const revalidarEnFoco = useCallback(() => {
    void refresh({ background: true });
  }, [refresh]);
  useRevalidateOnFocus(revalidarEnFoco, Boolean(instanceId));

  // Lee el VIN de la instancia (best-effort; su fallo no bloquea el checklist).
  useEffect(() => {
    if (!instanceId) {
      vinRef.current = null;
      return;
    }
    let active = true;
    tramitesClient
      .getInstance(instanceId, tenantId)
      .then((detail) => {
        if (active)
          vinRef.current =
            detail?.fieldValues?.find((f) => f.fieldKey === 'vin')?.valueText?.trim() || null;
      })
      .catch(() => {});
    return () => {
      active = false;
    };
  }, [instanceId, tenantId]);

  /** `cambio` presente ⇒ reemplazo del Super Admin: va con motivo y sus errores los muestra la ventana. */
  const subir = useCallback(
    async (tipo: string, original: File, cambio?: { motivo: string; attachmentId?: string }) => {
      if (!instanceId) return false;

      const cambiarConMotivo = (archivo: File, motivo: string, attachmentId?: string) =>
        tramitesClient.adminCargarDocumento(
          instanceId,
          { file: archivo, tipo, observacion: motivo, ...(attachmentId ? { attachmentId } : {}) },
          tenantId,
        );

      // Una sola lectura del disco, antes de OCR y de la subida. El resto trabaja con la copia.
      let file: File;
      try {
        file = await copiarArchivoEnMemoria(original);
      } catch (err) {
        setState((s) => ({
          ...s,
          analyzingTipos: withoutTipoInSet(s.analyzingTipos, tipo),
          error: err instanceof Error && err.message.trim() ? err.message : MENSAJE_ARCHIVO_NO_LEGIBLE,
        }));
        return false;
      }

      let fileToUpload = file;
      // HU #12776 — ¿este cargue ya le dijo al backend qué fecha tiene el certificado?
      let ocrPersistido = false;
      // Bug #14559 — veredicto que se declara al registrar (solo códigos; undefined = tipo sin OCR).
      let veredicto: AttachmentOcrVerdict | undefined;
      const usaOcr = esTipoOcr(await cargarTiposOcr(), tipo);
      const analizaAhora = usaOcr && file.size <= OCR_MAX_BYTES;

      // Reemplazo: la marca es del archivo anterior. Se apaga al instante (no al terminar el OCR)
      // para no dejar el rechazo viejo mientras se analiza el nuevo.
      setState((s) => ({
        ...s,
        error: null,
        ocrResults: withoutOcrForTipo(s.ocrResults, tipo),
        analyzingTipos: analizaAhora ? withTipoInSet(s.analyzingTipos, tipo) : s.analyzingTipos,
      }));

      if (analizaAhora) {
        // HU #11996 — el OCR NUNCA impide cargar. Antes, un fallo HTTP aquí hacía `return false` y el
        // documento no se subía: como el proveedor devuelve 503 ante cualquier problema suyo (sin key,
        // caído, respuesta inválida), una caída de la IA dejaba al operador sin poder adjuntar NADA de
        // los tipos con OCR. Ahora se degrada igual que un archivo de 10–20 MB: sube y queda "no
        // analizado". El análisis es una ayuda, no una compuerta.
        let ocr: DocumentOcrResult | null = null;
        try {
          ocr = await tramitesClient.analyzeDocument(tipo.toLowerCase(), file, tenantId);
        } catch {
          veredicto = { status: 'skipped', reason: 'analisis_fallido' };
          setState((s) => ({
            ...s,
            analyzingTipos: withoutTipoInSet(s.analyzingTipos, tipo),
            ocrResults: {
              ...s.ocrResults,
              [tipo]: {
                status: 'skipped',
                motivo: MOTIVO_ANALISIS_FALLIDO,
                data: null,
              },
            },
          }));
        }

        if (ocr) {
        const evaluation = evaluateOcr(ocr.data, vinRef.current, ocr.ok);
        const ocrUi: OcrUiResult = {
          status: evaluation.rechazado ? 'rejected' : 'verified',
          motivo: evaluation.motivo,
          data: ocr.data,
        };
        veredicto = evaluation.rechazado
          ? { status: 'rejected', ...(evaluation.codigo ? { reason: evaluation.codigo } : {}) }
          : { status: 'verified' };

        // PDF multi-documento → se sube el recorte, no el original.
        if (ocr.extractedPdfBase64) {
          fileToUpload = base64ToPdfFile(ocr.extractedPdfBase64, file.name);
        }

        // Ambas modalidades suben igual aunque el OCR quede rechazado: el rechazo no bloquea
        // el cargue, solo queda marcado en la UI (ocrResults[tipo].status = 'rejected').
        setState((s) => ({
          ...s,
          analyzingTipos: withoutTipoInSet(s.analyzingTipos, tipo),
          ocrResults: { ...s.ocrResults, [tipo]: ocrUi },
        }));

        // HU #10975 — persistir en field_values lo que el OCR extrajo, para que el certificado de
        // vigencia SOAT y RTM deje de salir con celdas en blanco. Solo con el documento VERIFICADO:
        // de un documento rechazado (tipo equivocado o VIN que no cruza) no se toma ningún dato.
        // Best-effort deliberado: si esta llamada falla, el adjunto ya se sube igual — el documento
        // es el entregable y los field_values son un enriquecimiento del certificado, así que un
        // fallo aquí no puede costarle al operador el cargue que ya hizo.
        if (!evaluation.rechazado && ocr.data && OCR_TIPOS_PERSISTIBLES.some((x) => x.toLowerCase() === tipo.toLowerCase())) {
          try {
            await tramitesClient.persistOcrFields(instanceId, tipo.toLowerCase(), ocr.data, tenantId);
            ocrPersistido = true;
          } catch {
            // Silencio intencionado: ver comentario de arriba.
          }
        }
        }
      } else if (usaOcr && file.size > OCR_MAX_BYTES) {
        // 10–20 MB: se salta el OCR (excede el límite del análisis), se sube igual y se marca "no analizado".
        veredicto = { status: 'skipped', reason: 'excede_tamano' };
        setState((s) => ({
          ...s,
          ocrResults: {
            ...s.ocrResults,
            [tipo]: {
              status: 'skipped',
              motivo: MOTIVO_EXCEDE_TAMANO,
              data: null,
            },
          },
        }));
      }

      // HU #12776 — certificado de Cámara de Comercio cuyo OCR no se pudo usar (rechazado, fallido o
      // saltado por tamaño): se avisa igual, sin campos, para que el backend retire la fecha del
      // certificado ANTERIOR. Si se quedara, la alerta de vigencia hablaría de otro documento.
      if (!ocrPersistido && /^camara_comercio_/i.test(tipo)) {
        try {
          await tramitesClient.persistOcrFields(instanceId, tipo.toLowerCase(), {}, tenantId);
        } catch {
          // Best-effort, igual que la persistencia normal: el cargue no depende de esto.
        }
      }

      // 2) Subida a S3 (flujo presign → S3 → register existente). Varios tipos en paralelo.
      setState((s) => ({
        ...s,
        uploadingTipos: withTipoInSet(s.uploadingTipos, tipo),
      }));
      try {
        // Bug #14559 — el veredicto viaja en el register; sin OCR se llama como siempre (4 argumentos).
        if (cambio) {
          await cambiarConMotivo(fileToUpload, cambio.motivo, cambio.attachmentId);
        } else if (veredicto) {
          await tramitesClient.uploadAttachment(instanceId, tipo, fileToUpload, tenantId, veredicto);
        } else {
          await tramitesClient.uploadAttachment(instanceId, tipo, fileToUpload, tenantId);
        }
        setState((s) => ({
          ...s,
          uploadingTipos: withoutTipoInSet(s.uploadingTipos, tipo),
        }));
        await refresh();
        return true;
      } catch (err) {
        if (cambio) {
          setState((s) => ({ ...s, uploadingTipos: withoutTipoInSet(s.uploadingTipos, tipo) }));
          throw err;
        }
        // HU #15271 — había un documento que esta pantalla no conocía: se pide el motivo y se reemplaza.
        if (esMotivoRequerido(err)) {
          setState((s) => ({ ...s, uploadingTipos: withoutTipoInSet(s.uploadingTipos, tipo) }));
          return pedirMotivo({
            accion: 'reemplazar',
            documento: nombreDocumento(tipo),
            ejecutar: async (motivo) => {
              await cambiarConMotivo(fileToUpload, motivo);
              await refresh();
            },
          });
        }
        setState((s) => ({
          ...s,
          uploadingTipos: withoutTipoInSet(s.uploadingTipos, tipo),
          // HU #13266 (AC3) — 409 `adjunto_bloqueado_flito`: copy de FLITO, sin código técnico.
          error: esLecturaDeArchivoDenegada(err)
            ? MENSAJE_ARCHIVO_NO_LEGIBLE
            : mensajeErrorAdjunto(err, 'Error al subir el documento'),
        }));
        // FLITO cargó ese tipo mientras la pantalla estaba abierta: se relee para que la casilla
        // muestre su adjunto (etiqueta y sin acciones) en vez de seguir ofreciendo «Adjuntar».
        const problem = (err as { problem?: { error?: unknown } | null } | null)?.problem;
        if (problem?.error === CODIGO_ADJUNTO_BLOQUEADO_FLITO) void refresh({ background: true });
        return false;
      }
    },
    [instanceId, tenantId, refresh, pedirMotivo, nombreDocumento],
  );

  const upload = useCallback(
    async (tipo: string, original: File) => {
      // Los tipos múltiples («otro») acumulan: subir ahí nunca reemplaza.
      const vigente =
        exigeMotivo && !esTipoDocumentoMultiple(tipo)
          ? state.attachments.find((a) => a.tipo.toLowerCase() === tipo.toLowerCase())
          : undefined;
      if (!vigente) return subir(tipo, original);
      return pedirMotivo({
        accion: 'reemplazar',
        documento: nombreDocumento(tipo),
        ejecutar: (motivo) => subir(tipo, original, { motivo, attachmentId: vigente.id }),
      });
    },
    [exigeMotivo, state.attachments, subir, pedirMotivo, nombreDocumento],
  );

  /** `motivo` presente ⇒ borrado del Super Admin: sus errores los muestra la ventana. */
  const borrar = useCallback(
    async (attachmentId: string, motivo?: string): Promise<boolean> => {
      if (!instanceId) return false;
      setState((s) => {
        const att = s.attachments.find((a) => a.id === attachmentId);
        return {
          ...s,
          deletingId: attachmentId,
          error: null,
          ocrResults: att ? withoutOcrForTipo(s.ocrResults, att.tipo) : s.ocrResults,
        };
      });
      try {
        if (motivo) {
          await tramitesClient.deleteAttachment(instanceId, attachmentId, tenantId, motivo);
        } else {
          await tramitesClient.deleteAttachment(instanceId, attachmentId, tenantId);
        }
        setState((s) => ({ ...s, deletingId: null }));
        await refresh();
        return true;
      } catch (err) {
        const adjunto = attachmentsRef.current.find((a) => a.id === attachmentId) ?? null;
        if (motivo) {
          setState((s) => ({ ...s, deletingId: null }));
          throw err;
        }
        if (esMotivoRequerido(err)) {
          setState((s) => ({ ...s, deletingId: null }));
          return pedirMotivo({
            accion: 'borrar',
            documento: nombreDocumento(adjunto?.tipo ?? ''),
            ejecutar: async (m) => {
              await tramitesClient.deleteAttachment(instanceId, attachmentId, tenantId, m);
              await refresh();
            },
          });
        }
        setState((s) => ({
          ...s,
          deletingId: null,
          // HU #13266 (AC3) — 409 `adjunto_protegido` de un adjunto de FLITO: no «lo genera el sistema».
          error: mensajeErrorAdjunto(err, 'Error al borrar el documento', adjunto),
        }));
        return false;
      }
    },
    [instanceId, tenantId, refresh, pedirMotivo, nombreDocumento],
  );

  const remove = useCallback(
    async (attachmentId: string) => {
      if (!exigeMotivo) return borrar(attachmentId);
      const adjunto = state.attachments.find((a) => a.id === attachmentId);
      return pedirMotivo({
        accion: 'borrar',
        documento: adjunto ? nombreDocumento(adjunto.tipo) : 'Documento',
        ejecutar: (motivo) => borrar(attachmentId, motivo),
      });
    },
    [exigeMotivo, state.attachments, borrar, pedirMotivo, nombreDocumento],
  );

  const clearError = useCallback(() => {
    setState((s) => ({ ...s, error: null }));
  }, []);

  return { state, refresh, upload, remove, clearError, dialogoMotivo };
}
