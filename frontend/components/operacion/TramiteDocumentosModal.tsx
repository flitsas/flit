'use client';

import { resolverVisorUrl } from '@/lib/documents/visor-url';
import { useCallback, useEffect, useState } from 'react';
import { Icono } from "@flit/ui/Icono";
import { Modal } from '@/components/atom/Modal';
import { DocumentPreviewModal } from '@/components/shared/DocumentPreviewModal';
import { ICON_BUTTON_HIT_AREA } from '@/components/atom/RowActions';
import { tramitesClient } from '@/lib/api/tramites-client';
import { documentLabel } from '@/lib/tramites/document-labels';
import {
  COPY_DESCARGA_SIN_AUDITORIA,
  COPY_DOCUMENTOS_FUERA_DE_ALCANCE,
  isAuditUnavailable,
  isScopeRejection,
} from '@/lib/tramites/network-scope';
import { formatFechaHora } from '@/lib/format/date';
import type {
  ConsolidadoEntregaResult,
  ProcedureAttachment,
} from '@/lib/api/types/procedure-runtime';
import { esDocumentoDefinitivo } from '@/lib/tramites/consolidado-entrega';
import { AvisoDocumentoFinal } from '@/components/shared/AvisoDocumentoFinal';
import { AvisoFalloRegeneracion } from '@/components/shared/AvisoFalloRegeneracion';
import { detectarFalloRegeneracion } from '@/lib/tramites/fallo-regeneracion-consolidado';
import { mensajeErrorConsolidadoAmigable } from '@/lib/tramites/errores-consolidado';
import { nombreConsolidadoRespaldo } from '@/lib/tramites/consolidado-entrega-ot';
import { findConsolidadoDescargable } from './ExpedienteVisor';
import { soloVigentes } from '@/lib/documents/vigencia';
import { repartirAnteriores } from '@/lib/documents/versiones';
import {
  AvisoDocumentosAnteriores,
  DocumentosAnteriores,
  DocumentosAnterioresSinFila,
  useDocumentosAnteriores,
} from '@/components/shared/DocumentosAnteriores';

/**
 * HU #11054 / HU #11055 — consulta de los documentos de un trámite DESDE EL LISTADO, sin entrar al
 * wizard. Reutiliza el andamiaje que ya existía en el módulo de OT (ADR-0029): la URL prefirmada de
 * `preview-url` y el {@link DocumentPreviewModal} (PDF en iframe, imagen, y descarga como fallback
 * cuando el formato no se puede previsualizar).
 */

const BORDER = 'var(--border)';
const BLUE = 'var(--color-flit-brand)';

/**
 * Lo mínimo que el visor necesita de un adjunto. `ProcedureAttachment` encaja aquí tal cual, y el
 * listado puede abrir el consolidado con solo el id que trae el resumen (HU #11056), sin pedir
 * primero los adjuntos del trámite.
 */
export interface PreviewTarget {
  id: string;
  tipo: string;
  filename: string;
  mimetype: string;
  /** HU #15255 — versión anterior: se ve y se descarga por los endpoints de versiones. */
  esVersion?: boolean;
}

/**
 * Previsualización de un adjunto de trámite. Vive en un hook porque lo usan dos entradas distintas
 * del listado: el panel de documentos (HU #11054) y la acción directa al expediente consolidado
 * (HU #11055), que abre el visor sin pasar por la lista.
 */
export interface AttachmentPreviewOptions {
  /**
   * HU #12411 — trámite de un cliente hijo abierto por la cabeza de red: «Ver» y «Descargar» van
   * por las rutas proxeadas `network/**` (contrato B5 #12410). NUNCA se pide `preview-url`
   * (dirección prefirmada): el visor se alimenta del mismo binario de descarga re-empaquetado
   * como blob en memoria. Por defecto `false`: el trámite propio no cambia (AC4/AC5).
   */
  consultaMode?: boolean;
  /**
   * Bug #14912 — radicado y placa del trámite en pantalla. Solo arman el nombre de respaldo del
   * consolidado cuando ni la entrega ni `Content-Disposition` traen el nombre del servidor.
   */
  nombreRespaldo?: { radicado?: string | null; placa?: string | null };
}

/** Bug #14912 — consolidados que se piden a la ruta de entrega (no por el adjunto persistido). */
export type TipoConsolidado = 'consolidado' | 'consolidado_maestro';

/** Respaldo cuando la entrega falla sin un código conocido. */
export const COPY_ENTREGA_CONSOLIDADO_FALLIDA = 'No se pudo obtener el consolidado vigente.';

/**
 * HU #12786 — mensaje cuando la ruta de entrega del consolidado falla (404/409/503/red). Security B2
 * (Épica #12760): el código o `detail` del backend NO se pinta; se traduce con el mapa compartido.
 */
function mensajeEntregaFallida(e: unknown): string {
  return mensajeErrorConsolidadoAmigable(e, COPY_ENTREGA_CONSOLIDADO_FALLIDA);
}

export function useAttachmentPreview(
  instanceId: string | null,
  tenantId?: string,
  options: AttachmentPreviewOptions = {},
) {
  const consultaMode = options.consultaMode === true;
  const respaldoRadicado = options.nombreRespaldo?.radicado ?? null;
  const respaldoPlaca = options.nombreRespaldo?.placa ?? null;
  const [doc, setDoc] = useState<PreviewTarget | null>(null);
  const [url, setUrl] = useState<string | null>(null);
  /** Bug #14912 — URL propia del API para el PDF del consolidado (preview-url `visorUrl`). */
  const [visorUrl, setVisorUrl] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  /**
   * HU #12411 — última acción rechazada por 503 `audit_unavailable` (auditoría fail-closed). Solo en
   * modo consulta. Mientras exista, la UI ofrece «Reintentar», que repite exactamente esa acción.
   */
  const [pendienteAuditoria, setPendienteAuditoria] = useState<{
    kind: 'open' | 'download';
    target: PreviewTarget;
  } | null>(null);
  /**
   * HU #12786 — última respuesta de la ruta de entrega del consolidado. Dice si el PDF servido es el
   * definitivo (AC4) y con qué `modo` se resolvió. `null` fuera del flujo del consolidado.
   */
  const [entrega, setEntrega] = useState<ConsolidadoEntregaResult | null>(null);

  /** Libera el objectURL anterior: son blobs en memoria del navegador. */
  const revoke = useCallback(() => {
    setVisorUrl(null);
    setUrl((prev) => {
      if (prev?.startsWith('blob:')) URL.revokeObjectURL(prev);
      return null;
    });
  }, []);

  const close = useCallback(() => {
    revoke();
    setDoc(null);
    setError(null);
    setLoading(false);
    setPendienteAuditoria(null);
    setEntrega(null);
  }, [revoke]);

  const open = useCallback(
    async (attachment: PreviewTarget) => {
      if (!instanceId) return;
      setDoc(attachment);
      revoke();
      setError(null);
      setPendienteAuditoria(null);
      setLoading(true);
      try {
        if (consultaMode) {
          // HU #12411 (AC2) — sin dirección prefirmada: el binario llega por la ruta de red y se
          // muestra desde un objectURL local. Un rechazo de alcance (403/404) no es fallo técnico.
          const { blob, mimetype } = await tramitesClient.downloadNetworkAttachment(
            instanceId,
            attachment.id,
            attachment.filename,
          );
          const type = attachment.mimetype || mimetype;
          setUrl(URL.createObjectURL(type ? new Blob([blob], { type }) : blob));
          return;
        }
        const res: { url: string; filename?: string | null; visorUrl?: string | null } =
          attachment.esVersion
            ? await tramitesClient.fetchDocumentoVersionPreviewUrl(instanceId, attachment.id, tenantId)
            : await tramitesClient.fetchAttachmentPreviewUrl(instanceId, attachment.id, tenantId);
        if (!res?.url) {
          setError('El servidor no devolvió una URL de previsualización.');
          return;
        }
        // Bug #14912 — nombre del servidor para consolidado/maestro abierto por id.
        const nombreServidor = res.filename;
        if (nombreServidor && esTipoConsolidado(attachment.tipo)) {
          setDoc((prev) => (prev && prev.id === attachment.id ? { ...prev, filename: nombreServidor } : prev));
        }
        const visorResuelta = resolverVisorUrl(res.visorUrl);
        if (visorResuelta) {
          // El API entrega el PDF con su nombre: el visor abre esa URL directo, sin bajar el blob.
          setVisorUrl(visorResuelta);
          setUrl(visorResuelta);
          return;
        }
        // El file-manager sirve el objeto como binary/octet-stream y SIN Content-Disposition, así que
        // un <iframe> apuntando a la URL prefirmada dispara la descarga en vez de mostrar el PDF. Se
        // re-empaquetan los bytes como Blob con el mimetype real para forzar el render inline; es la
        // misma técnica que ya usaba el módulo de OT (`OtDocumentosTab`).
        const raw = await fetch(res.url).then((r) => {
          if (!r.ok) throw new Error(String(r.status));
          return r.blob();
        });
        const typed = attachment.mimetype ? new Blob([raw], { type: attachment.mimetype }) : raw;
        setUrl(URL.createObjectURL(typed));
      } catch (e: unknown) {
        if (consultaMode && isAuditUnavailable(e)) {
          // 503 fail-closed: no hay binario, así que tampoco visor. Aviso reintentable en la sección.
          setDoc(null);
          setError(COPY_DESCARGA_SIN_AUDITORIA);
          setPendienteAuditoria({ kind: 'open', target: attachment });
          return;
        }
        if (consultaMode && isScopeRejection(e)) {
          setError(COPY_DOCUMENTOS_FUERA_DE_ALCANCE);
          return;
        }
        if (attachment.esVersion) {
          setError('No se pudo abrir el documento anterior. Puedes descargarlo.');
          return;
        }
        setError(
          e instanceof Error && e.message
            ? `No se pudo abrir el documento (${e.message}). Puedes descargarlo.`
            : 'No se pudo abrir el documento. Puedes descargarlo.',
        );
      } finally {
        setLoading(false);
      }
    },
    [instanceId, tenantId, revoke, consultaMode],
  );

  /**
   * Descarga un adjunto. Sirve para dos cosas: el fallback del visor cuando el formato no admite
   * previsualización (sin argumento: el documento abierto) y la descarga directa desde la lista
   * (con argumento: NO abre el visor).
   */
  const download = useCallback(
    async (attachment?: PreviewTarget) => {
      const target = attachment ?? doc;
      if (!instanceId || !target) return;
      setPendienteAuditoria(null);
      try {
        const { blob, filename } = consultaMode
          ? await tramitesClient.downloadNetworkAttachment(instanceId, target.id, target.filename)
          : target.esVersion
            ? await tramitesClient.downloadDocumentoVersion(
                instanceId,
                target.id,
                tenantId,
                target.filename,
              )
            : await tramitesClient.downloadAttachment(
              instanceId,
              target.id,
              tenantId,
              target.filename,
            );
        const objectUrl = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = objectUrl;
        // Bug #14912 — el consolidado se guarda con el nombre que dio la entrega del servidor.
        const esCons = target.tipo === 'consolidado' || target.tipo === 'consolidado_maestro';
        a.download = esCons
          ? target.filename ||
            filename ||
            nombreConsolidadoRespaldo(target.tipo, respaldoRadicado, respaldoPlaca)
          : filename || target.filename;
        document.body.appendChild(a);
        a.click();
        a.remove();
        URL.revokeObjectURL(objectUrl);
      } catch (e: unknown) {
        if (consultaMode && isAuditUnavailable(e)) {
          setError(COPY_DESCARGA_SIN_AUDITORIA);
          setPendienteAuditoria({ kind: 'download', target });
          return;
        }
        if (consultaMode && isScopeRejection(e)) {
          setError(COPY_DOCUMENTOS_FUERA_DE_ALCANCE);
          return;
        }
        setError(
          !target.esVersion && e instanceof Error ? e.message : 'No se pudo descargar el documento.',
        );
      }
    },
    [instanceId, doc, tenantId, consultaMode, respaldoRadicado, respaldoPlaca],
  );

  /**
   * HU #12786 — pide el consolidado VIGENTE a `GET …/consolidado/entrega` (una sola petición) y
   * devuelve el adjunto que hay que servir. El backend reconstruye solo si la bandera de vigencia
   * está abajo; si está arriba responde `modo: "vigente"` con el cacheado. El `attachmentId` del
   * resumen o de la lista de adjuntos NO se usa: puede ser el PDF antiguo.
   */
  const resolverConsolidado = useCallback(
    async (tipo: TipoConsolidado = 'consolidado'): Promise<PreviewTarget | null> => {
      if (!instanceId) return null;
      const res = await tramitesClient.entregarConsolidado(
        instanceId,
        tipo === 'consolidado_maestro' ? { tipo } : {},
        tenantId,
      );
      setEntrega(res);
      const tipoRes = res.document.tipo || tipo;
      return {
        id: res.document.attachmentId,
        tipo: tipoRes,
        filename:
          res.document.filename ||
          nombreConsolidadoRespaldo(tipoRes, respaldoRadicado, respaldoPlaca),
        mimetype: 'application/pdf',
      };
    },
    [instanceId, tenantId, respaldoRadicado, respaldoPlaca],
  );

  /**
   * HU #12786 (AC1/AC2/AC3) — abre el visor con el consolidado vigente. Mientras se resuelve la
   * entrega el visor ya está abierto en «cargando» con un marcador sin id; si la entrega falla, el
   * visor muestra el error (sin botón de descarga: no hay adjunto que bajar).
   */
  const openConsolidado = useCallback(
    async (filename?: string, tipo: TipoConsolidado = 'consolidado') => {
      if (!instanceId) return;
      const nombreMarcador =
        filename || nombreConsolidadoRespaldo(tipo, respaldoRadicado, respaldoPlaca);
      revoke();
      setEntrega(null);
      setError(null);
      setPendienteAuditoria(null);
      setDoc({ id: '', tipo, filename: nombreMarcador, mimetype: 'application/pdf' });
      setLoading(true);
      let target: PreviewTarget | null;
      try {
        target = await resolverConsolidado(tipo);
      } catch (e: unknown) {
        setError(mensajeEntregaFallida(e));
        setLoading(false);
        return;
      }
      if (target) await open(target);
    },
    [instanceId, revoke, resolverConsolidado, open, respaldoRadicado, respaldoPlaca],
  );

  /**
   * HU #12786 (AC1/AC3) — descarga directa del consolidado vigente: una petición a la entrega y una
   * a la descarga del adjunto que devolvió. No abre el visor.
   */
  const downloadConsolidado = useCallback(async (tipo: TipoConsolidado = 'consolidado') => {
    if (!instanceId) return;
    setError(null);
    setEntrega(null);
    let target: PreviewTarget | null;
    try {
      target = await resolverConsolidado(tipo);
    } catch (e: unknown) {
      setError(mensajeEntregaFallida(e));
      return;
    }
    if (target) await download(target);
  }, [instanceId, resolverConsolidado, download]);

  /**
   * HU #12411 — repite la acción rechazada por `audit_unavailable`. `null` cuando no hay nada que
   * reintentar (el 403/404 de alcance NO es reintentable: repetirlo no cambiaría nada).
   */
  const reintentar = pendienteAuditoria
    ? () => {
        const { kind, target } = pendienteAuditoria;
        setError(null);
        void (kind === 'open' ? open(target) : download(target));
      }
    : null;

  return {
    doc,
    url,
    visorUrl,
    loading,
    error,
    open,
    close,
    download,
    reintentar,
    entrega,
    /** HU #12786 (AC4) — el consolidado servido es el documento final del trámite. */
    definitivo: esDocumentoDefinitivo(entrega),
    /**
     * HU #12799 — la entrega sirvió el consolidado ANTERIOR porque regenerarlo falló. Esta vía no
     * conoce la vigencia del trámite, así que el aviso va sin fecha (no se inventa).
     */
    fallo: detectarFalloRegeneracion(entrega),
    openConsolidado,
    downloadConsolidado,
  };
}

/**
 * HU #12411 — aviso de una descarga/apertura fallida cuando el visor NO está abierto. Con
 * `reintentar` (503 `audit_unavailable`) añade el botón; con el 403/404 de alcance o un fallo técnico
 * solo el texto, como hasta ahora.
 */
export function AvisoDescargaFallida({
  preview,
  className,
}: {
  preview: Pick<ReturnType<typeof useAttachmentPreview>, 'doc' | 'error' | 'reintentar'>;
  className?: string;
}) {
  if (preview.doc !== null || !preview.error) return null;
  return (
    <div className={`flex flex-col items-start gap-2 ${className ?? ''}`} role="alert">
      <p className="text-xs" style={{ color: 'var(--destructive)' }}>
        {preview.error}
      </p>
      {preview.reintentar ? (
        <button
          type="button"
          onClick={preview.reintentar}
          aria-label="Reintentar la descarga del documento"
          className="rounded-xl border px-3 py-1.5 text-xs font-semibold transition hover:bg-flit-brand/10 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-2"
          style={{ borderColor: BLUE, color: BLUE }}
        >
          Reintentar
        </button>
      ) : null}
    </div>
  );
}

function esTipoConsolidado(tipo: string | undefined): boolean {
  return tipo === 'consolidado' || tipo === 'consolidado_maestro';
}

function downloadDe(preview: ReturnType<typeof useAttachmentPreview>): () => void {
  const doc = preview.doc;
  return () => void preview.download(doc ?? undefined);
}

/** Visor del adjunto abierto por {@link useAttachmentPreview}. Nada si no hay documento abierto. */
export function AttachmentPreview({
  preview,
}: {
  preview: ReturnType<typeof useAttachmentPreview>;
}) {
  return (
    <DocumentPreviewModal
      open={preview.doc !== null}
      onClose={preview.close}
      title={preview.doc ? documentLabel(preview.doc.tipo) : 'Documento'}
      mimetype={preview.doc?.mimetype ?? null}
      url={preview.url}
      loading={preview.loading}
      error={preview.error}
      // HU #12786 — el marcador del consolidado (sin id) aún no tiene adjunto que descargar.
      // Bug #14912 — se captura el documento ya resuelto: el visor lo entrega a otra pestaña y
      // cierra, y la descarga del aviso necesita su id y su nombre del servidor.
      onDownload={preview.doc?.id ? downloadDe(preview) : undefined}
      descargaEnAviso={esTipoConsolidado(preview.doc?.tipo)}
      visorUrl={preview.visorUrl}
      notice={
        preview.definitivo || preview.fallo ? (
          <div className="space-y-2">
            {preview.definitivo ? <AvisoDocumentoFinal /> : null}
            {preview.fallo ? <AvisoFalloRegeneracion fallo={preview.fallo} /> : null}
          </div>
        ) : undefined
      }
    />
  );
}

export interface TramiteDocumentosModalProps {
  open: boolean;
  onClose: () => void;
  instanceId: string | null;
  /** Radicado, para titular el panel con el trámite que se está consultando. */
  referenceNumber: string;
  /** Tenant de la fila: el SuperAdmin consulta trámites de otras compañías. */
  tenantId?: string;
  /** Bug #14912 — placa del trámite (nombre de respaldo del consolidado). */
  placa?: string | null;
}

/**
 * HU #12786 / Bug #14912 — el consolidado del wizard y el maestro van por la ruta de entrega
 * (vigente), no por el adjunto persistido de la lista, que puede ser el antiguo.
 */
function tipoConsolidado(d: Pick<ProcedureAttachment, 'tipo'>): TipoConsolidado | null {
  const t = (d.tipo ?? '').toLowerCase();
  return t === 'consolidado' || t === 'consolidado_maestro' ? t : null;
}

/** Panel de documentos del expediente de un trámite, abierto desde la fila del listado. */
export function TramiteDocumentosModal({
  open,
  onClose,
  instanceId,
  referenceNumber,
  tenantId,
  placa = null,
}: TramiteDocumentosModalProps) {
  const [docs, setDocs] = useState<ProcedureAttachment[]>([]);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const preview = useAttachmentPreview(instanceId, tenantId, {
    nombreRespaldo: { radicado: referenceNumber, placa },
  });

  useEffect(() => {
    if (!open || !instanceId) return;

    let cancelled = false;
    const load = async () => {
      setLoading(true);
      setError(null);
      try {
        const list = await tramitesClient.getAttachments(instanceId, tenantId);
        if (!cancelled) setDocs(list);
      } catch (e: unknown) {
        if (!cancelled) {
          setError(e instanceof Error ? e.message : 'No se pudieron cargar los documentos.');
          setDocs([]);
        }
      } finally {
        if (!cancelled) setLoading(false);
      }
    };
    void load();

    return () => {
      cancelled = true;
    };
  }, [open, instanceId, tenantId]);

  // HU #15255 — solo Super Admin: los anteriores van dentro de la fila de su documento vigente.
  const historial = useDocumentosAnteriores({
    instanceId,
    tenantId,
    adjuntos: docs,
    activo: open,
  });
  const vigentes = soloVigentes(docs);
  const reparto = repartirAnteriores(
    historial.anteriores,
    vigentes.map((d) => ({ key: d.id, tipo: d.tipo, ids: [d.id] })),
  );

  return (
    <>
      <Modal
        open={open}
        onClose={onClose}
        title={`Documentos · ${referenceNumber}`}
        icono="documento"
        size="xl"
      >
        {loading && (
          <div
            className="space-y-2 py-2"
            role="status"
            aria-busy="true"
            aria-label="Cargando documentos del trámite"
          >
            {[0, 1, 2].map((i) => (
              <div key={i} className="h-14 animate-pulse rounded-xl bg-secondary" />
            ))}
          </div>
        )}

        {!loading && error && (
          <p className="py-4 text-sm" style={{ color: 'var(--destructive)' }} role="alert">
            {error}
          </p>
        )}

        {!loading && !error && docs.length === 0 && (
          <p className="py-6 text-center text-sm opacity-70">
            Este trámite aún no tiene documentos en el expediente.
          </p>
        )}

        {!loading && !error && (
          <>
            <AvisoDocumentosAnteriores estado={historial} className="mb-2" />
            {reparto.sinFila.length > 0 ? (
              <div className="mb-2">
                <DocumentosAnterioresSinFila
                  anteriores={reparto.sinFila}
                  onVer={(a) => void preview.open(a)}
                  onDescargar={(a) => void preview.download(a)}
                />
              </div>
            ) : null}
          </>
        )}

        {!loading && !error && docs.length > 0 && (
          <>
            <ul className="space-y-2" aria-label="Documentos del trámite">
              {vigentes.map((d) => (
                <li key={d.id} className="rounded-xl border p-3" style={{ borderColor: BORDER }}>
                  <div className="flex items-center gap-3">
                  <Icono nombre="documento" className="h-4 w-4 shrink-0" style={{ color: BLUE }} />
                  <div className="min-w-0 flex-1">
                    <p className="truncate text-xs font-semibold text-foreground">
                      {documentLabel(d.tipo)}
                    </p>
                    <p className="truncate text-xs opacity-60">
                      {d.filename} · {formatFechaHora(d.uploadedAt)}
                    </p>
                  </div>
                  {/* Mismo par de botones de icono que el módulo de OT (`OtDocumentosTab`): ojo para
                      previsualizar en azul de marca, flecha para descargar en color de texto. */}
                  <button
                    type="button"
                    // HU #12786 (AC2) — el consolidado se pide a la ruta de entrega (vigente), no
                    // al adjunto persistido de la lista, que puede ser el antiguo.
                    onClick={() => {
                      const tc = tipoConsolidado(d);
                      void (tc ? preview.openConsolidado(d.filename, tc) : preview.open(d));
                    }}
                    className={`${ICON_BUTTON_HIT_AREA} shrink-0 rounded-lg border border-border p-1.5 text-flit-brand transition hover:bg-flit-brand/10`}
                    aria-label={`Previsualizar ${documentLabel(d.tipo)}`}
                    title="Previsualizar"
                  >
                    <Icono nombre="ojo" className="h-4 w-4" />
                  </button>
                  <button
                    type="button"
                    onClick={() => {
                      const tc = tipoConsolidado(d);
                      void (tc ? preview.downloadConsolidado(tc) : preview.download(d));
                    }}
                    className={`${ICON_BUTTON_HIT_AREA} shrink-0 rounded-lg border border-border p-1.5 text-foreground transition hover:bg-flit-brand/10`}
                    aria-label={`Descargar ${documentLabel(d.tipo)}`}
                    title="Descargar"
                  >
                    <Icono nombre="nube-bajar" className="h-4 w-4" />
                  </button>
                  </div>
                  {reparto.porFila[d.id] ? (
                    <div className="mt-2">
                      <DocumentosAnteriores
                        anteriores={reparto.porFila[d.id]}
                        nombre={documentLabel(d.tipo)}
                        onVer={(a) => void preview.open(a)}
                        onDescargar={(a) => void preview.download(a)}
                      />
                    </div>
                  ) : null}
                </li>
              ))}
            </ul>
            {(() => {
              // Bug #14912 — también con solo el maestro (Admin Company y Radicador lo descargan).
              const tipoDescarga = findConsolidadoDescargable(docs);
              if (!tipoDescarga) return null;
              return (
                <button
                  type="button"
                  className="mt-4 inline-flex items-center justify-center gap-2 rounded-full px-6 py-2.5 text-xs font-semibold text-white transition hover:opacity-95"
                  style={{
                    background: 'var(--di-gradient-action)',
                    boxShadow: 'var(--shadow-button)',
                  }}
                  onClick={() => void preview.downloadConsolidado(tipoDescarga)}
                  aria-label="Descargar todo · Expediente consolidado (PDF)"
                >
                  <Icono nombre="nube-bajar" className="h-3.5 w-3.5" />
                  Descargar todo · Expediente consolidado (PDF)
                </button>
              );
            })()}
          </>
        )}

        {/* HU #12786 (AC4) — descarga directa del definitivo: sin visor, el aviso va en el panel. */}
        {preview.doc === null && preview.definitivo && <AvisoDocumentoFinal className="mt-3" />}

        {/* Fallo de una descarga directa: el visor no está abierto, así que el aviso va aquí. */}
        {preview.doc === null && preview.error && (
          <p className="mt-3 text-xs" style={{ color: 'var(--destructive)' }} role="alert">
            {preview.error}
          </p>
        )}
      </Modal>

      <AttachmentPreview preview={preview} />
    </>
  );
}
