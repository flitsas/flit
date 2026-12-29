'use client';

import { useEffect, useState, type ReactNode } from 'react';
import { Icono } from "@flit/ui/Icono";
import {
  AttachmentPreview,
  AvisoDescargaFallida,
  useAttachmentPreview,
} from '@/components/operacion/TramiteDocumentosModal';
import { tramitesClient } from '@/lib/api/tramites-client';
import { useConsultaMode } from '@/components/operacion/ConsultaModeContext';
import {
  COPY_DOCUMENTOS_FUERA_DE_ALCANCE,
  ETIQUETA_SOLO_CONSULTA,
  describirErrorDeSeccion,
} from '@/lib/tramites/network-scope';
import { documentLabel } from '@/lib/tramites/document-labels';
import { DocumentCatalogCaption } from '@/components/shared/DocumentCatalogCaption';
import { findAttachmentByDocTipo, mismoDocTipo } from '@/lib/documents/doc-tipo';
import { repartirAnteriores, type DocumentoAnterior } from '@/lib/documents/versiones';
import {
  AvisoDocumentosAnteriores,
  DocumentosAnteriores,
  DocumentosAnterioresSinFila,
  useDocumentosAnteriores,
} from '@/components/shared/DocumentosAnteriores';
import { soloVigentes } from '@/lib/documents/vigencia';
import { formatFechaHora } from '@/lib/format/date';
import {
  ATTACHMENT_SOURCE_LABELS,
  type ChecklistItemView,
  type ProcedureAttachment,
} from '@/lib/api/types/procedure-runtime';
import {
  SeccionCargando,
  SeccionError,
  SeccionVacia,
  TarjetaDetalle,
  DetalleBadgeSoft,
  type SeccionDetalleProps,
} from './primitivos';
import { DETALLE_BLUE, DETALLE_GREEN, DETALLE_GOLD } from './detalle-visual';
import { etiquetaKit } from "@flit/ui/StatusBadge";

/**
 * Sección «Documentos» del modal de detalle (Frente C, `Paso3` de la propuesta).
 *
 * Dos listas del contrato, DELIBERADAMENTE separadas (ver nota del encargo):
 * - `getChecklist` → qué se le EXIGE al trámite; `satisfied` es la única fuente de si un
 *   requisito está cumplido. NUNCA se deriva de contar adjuntos.
 * - `getAttachments` → qué hay CARGADO. Se empareja con el checklist por `docTipo` ↔ `tipo`
 *   solo para ofrecer el botón de descarga; el estado del requisito no depende de este emparejamiento.
 *
 * La propuesta pinta un botón «Descargar paquete»: no existe una llamada que devuelva el paquete
 * completo del expediente (`downloadAttachment`/`getAttachments` solo dan adjuntos sueltos), así que
 * se omite — ver respuesta del encargo.
 *
 * HU #12411 — modo consulta (trámite de un cliente hijo abierto por la cabeza de red): la sección
 * lista SOLO los adjuntos por la ruta proxeada `network/**` (contrato B5 #12410) — no hay checklist
 * de red, y la ruta propia respondería 403 — y ofrece únicamente «Ver» y «Descargar» por esa misma
 * ruta. Nunca `preview-url`, nunca cargar/reemplazar/regenerar/eliminar. Un 403/404 es «fuera de tu
 * alcance», sin reintento. Un 503 `audit_unavailable` (auditoría fail-closed de la descarga) es
 * transitorio: alerta con «Reintentar», sin visor ni binario.
 */

const AZUL = DETALLE_BLUE;

function formatBytes(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes < 0) return '—';
  if (bytes < 1024) return `${bytes} B`;
  const units = ['KB', 'MB', 'GB'];
  let value = bytes / 1024;
  let unitIndex = 0;
  while (value >= 1024 && unitIndex < units.length - 1) {
    value /= 1024;
    unitIndex += 1;
  }
  return `${value.toFixed(value < 10 ? 1 : 0)} ${units[unitIndex]}`;
}

/** Botón de descarga común a las dos rejillas: mismo estilo, foco visible, nombre accesible. */
function DownloadButton({
  filename,
  onClick,
}: {
  filename: string;
  onClick: () => void;
}) {
  return (
    <button
      type="button"
      onClick={onClick}
      aria-label={`Descargar ${filename}`}
      title="Descargar"
      className="shrink-0 rounded-lg border p-1.5 transition hover:bg-flit-brand/10 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-2 border-border"
      style={{ color: AZUL }}
    >
      <Icono nombre="nube-bajar" className="h-3.5 w-3.5" />
    </button>
  );
}

/** Fila de un requisito del checklist: etiqueta (+ Opcional), badge tintado por `satisfied`, descarga. */
function RequisitoRow({
  item,
  attachment,
  onDownload,
  anteriores,
}: {
  item: ChecklistItemView;
  attachment: ProcedureAttachment | undefined;
  onDownload: (attachment: ProcedureAttachment) => void;
  anteriores?: ReactNode;
}) {
  return (
    <li className="flex flex-col gap-2 rounded-xl border px-3 py-2 border-border">
      <div className="flex items-center justify-between gap-2">
      <span className="min-w-0">
        <span className="block truncate text-xs font-medium text-foreground">
          <DocumentCatalogCaption nombre={item.label} codigo={item.docTipo ?? item.key} />
        </span>
        {!item.obligatorio ? (
          <span className="block text-xs text-muted-foreground">Opcional</span>
        ) : null}
      </span>
      <span className="flex shrink-0 items-center gap-2">
        <DetalleBadgeSoft
          text={item.satisfied ? '✓ Adjunto' : 'Sin adjuntar'}
          color={item.satisfied ? DETALLE_GREEN : DETALLE_GOLD}
          sinMarca={item.satisfied}
        />
        {attachment ? (
          <DownloadButton filename={attachment.filename} onClick={() => onDownload(attachment)} />
        ) : null}
      </span>
      </div>
      {anteriores}
    </li>
  );
}

/** Fila de un adjunto que no casa con ningún requisito del checklist («Otros adjuntos»). */
function AdjuntoRow({
  attachment,
  onDownload,
  anteriores,
}: {
  attachment: ProcedureAttachment;
  onDownload: (attachment: ProcedureAttachment) => void;
  anteriores?: ReactNode;
}) {
  return (
    <li className="flex flex-col gap-2 rounded-xl border px-3 py-2 border-border">
      <div className="flex items-center justify-between gap-2">
      <span className="min-w-0">
        <span className="block truncate text-xs font-medium text-foreground">
          {documentLabel(attachment.tipo)} · {attachment.filename}
        </span>
        <span className="block text-xs text-muted-foreground">
          {formatBytes(attachment.sizeBytes)} · {formatFechaHora(attachment.uploadedAt)}
        </span>
      </span>
      <DownloadButton filename={attachment.filename} onClick={() => onDownload(attachment)} />
      </div>
      {anteriores}
    </li>
  );
}

/**
 * HU #12411 — fila de un adjunto de la red: metadatos + «Ver» y «Descargar» (nada más). Los dos
 * botones llevan el nombre del archivo en su nombre accesible para que, navegando por lista de
 * botones, «Ver soat.pdf» y «Ver fur.pdf» sean distinguibles.
 */
function ConsultaRow({
  attachment,
  onVer,
  onDescargar,
}: {
  attachment: ProcedureAttachment;
  onVer: (attachment: ProcedureAttachment) => void;
  onDescargar: (attachment: ProcedureAttachment) => void;
}) {
  const origen = ATTACHMENT_SOURCE_LABELS[attachment.source] ?? attachment.source;
  return (
    <li className="flex items-center justify-between gap-2 rounded-xl border px-3 py-2 border-border">
      <span className="min-w-0">
        <span className="block truncate text-xs font-medium text-foreground">
          {documentLabel(attachment.tipo)} · {attachment.filename}
        </span>
        <span className="block text-xs text-muted-foreground">
          {formatBytes(attachment.sizeBytes)} · {formatFechaHora(attachment.uploadedAt)}
          {origen ? ` · ${origen}` : ''}
        </span>
      </span>
      <span className="flex shrink-0 items-center gap-1.5">
        <button
          type="button"
          onClick={() => onVer(attachment)}
          aria-label={`Ver ${attachment.filename}`}
          title="Ver"
          className="shrink-0 rounded-lg border p-1.5 transition hover:bg-flit-brand/10 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-2 border-border"
          style={{ color: AZUL }}
        >
          <Icono nombre="ojo" className="h-3.5 w-3.5" />
        </button>
        <DownloadButton filename={attachment.filename} onClick={() => onDescargar(attachment)} />
      </span>
    </li>
  );
}

/** Rótulo textual del modo consulta en la cabecera de la tarjeta (no depende del color). */
function RotuloSoloConsulta() {
  return (
    <span
      {...etiquetaKit('neutral', { className: 'shrink-0' })}
    >
      <Icono nombre="ojo" className="h-3.5 w-3.5" />
      {ETIQUETA_SOLO_CONSULTA}
    </span>
  );
}

/**
 * HU #12411 — sección «Documentos» en modo consulta. Es un componente aparte para que el camino
 * propio (`TramiteDetalleDocumentosPropio`) quede como hoy: mismas llamadas, misma UI (AC4/AC5).
 */
function TramiteDetalleDocumentosConsulta({ instanceId, tenantId }: SeccionDetalleProps) {
  const [attachments, setAttachments] = useState<ProcedureAttachment[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [fueraDeAlcance, setFueraDeAlcance] = useState(false);
  const [reloadKey, setReloadKey] = useState(0);

  // Ver/Descargar por la ruta de red, nunca `preview-url` (AC2).
  const preview = useAttachmentPreview(instanceId, tenantId, { consultaMode: true });

  useEffect(() => {
    let cancelled = false;
    const load = async () => {
      setLoading(true);
      setError(null);
      setFueraDeAlcance(false);
      try {
        // contrato B5 #12410
        const list = await tramitesClient.getNetworkAttachments(instanceId);
        if (!cancelled) setAttachments(list ?? []);
      } catch (e: unknown) {
        if (!cancelled) {
          const d = describirErrorDeSeccion(
            e,
            true,
            'No se pudieron cargar los documentos del trámite.',
            COPY_DOCUMENTOS_FUERA_DE_ALCANCE,
          );
          setError(d.mensaje);
          setFueraDeAlcance(d.fueraDeAlcance);
          setAttachments([]);
        }
      } finally {
        if (!cancelled) setLoading(false);
      }
    };
    void load();
    return () => {
      cancelled = true;
    };
  }, [instanceId, reloadKey]);

  const titulo = 'Documentos del trámite';

  if (loading) {
    return (
      <TarjetaDetalle titulo={titulo} accion={<RotuloSoloConsulta />}>
        <SeccionCargando etiqueta="Cargando documentos del trámite" />
      </TarjetaDetalle>
    );
  }

  if (error) {
    return (
      <TarjetaDetalle titulo={titulo} accion={<RotuloSoloConsulta />}>
        <SeccionError
          mensaje={error}
          contexto="los documentos del trámite"
          // AC3 — rechazo de alcance: estado (no alerta) y sin reintento.
          sinReintento={fueraDeAlcance}
          onReintentar={() => setReloadKey((k) => k + 1)}
        />
      </TarjetaDetalle>
    );
  }

  if (attachments.length === 0) {
    return (
      <TarjetaDetalle titulo={titulo} accion={<RotuloSoloConsulta />}>
        <SeccionVacia mensaje="Este trámite no tiene documentos registrados." />
      </TarjetaDetalle>
    );
  }

  return (
    <div className="flex flex-col gap-4">
      <TarjetaDetalle titulo={titulo} className="h-full" accion={<RotuloSoloConsulta />}>
        <ul
          className="grid grid-cols-1 gap-2 sm:grid-cols-2 lg:grid-cols-3"
          aria-label="Documentos del trámite (solo consulta)"
        >
          {soloVigentes(attachments).map((a) => (
            <ConsultaRow
              key={a.id}
              attachment={a}
              onVer={(att) => void preview.open(att)}
              onDescargar={(att) => void preview.download(att)}
            />
          ))}
        </ul>
      </TarjetaDetalle>

      {/* 403/404 de alcance: solo texto. 503 audit_unavailable: texto + «Reintentar». */}
      <AvisoDescargaFallida preview={preview} />

      <AttachmentPreview preview={preview} />
    </div>
  );
}

export function TramiteDetalleDocumentos(props: SeccionDetalleProps) {
  /**
   * HU #12362 (AC3) / HU #12411 — modo consulta: la sección solo CONSULTA por las rutas de red.
   * Se bifurca ANTES de cualquier efecto para que el camino propio no cambie ni una llamada.
   */
  const consultaMode = useConsultaMode();
  if (consultaMode) return <TramiteDetalleDocumentosConsulta {...props} />;
  return <TramiteDetalleDocumentosPropio {...props} />;
}

function TramiteDetalleDocumentosPropio({ instanceId, tenantId }: SeccionDetalleProps) {
  const [checklist, setChecklist] = useState<ChecklistItemView[]>([]);
  const [attachments, setAttachments] = useState<ProcedureAttachment[]>([]);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [fueraDeAlcance, setFueraDeAlcance] = useState(false);
  const [reloadKey, setReloadKey] = useState(0);
  const preview = useAttachmentPreview(instanceId, tenantId);

  useEffect(() => {
    let cancelled = false;
    const load = async () => {
      setLoading(true);
      setError(null);
      setFueraDeAlcance(false);
      try {
        const [checklistRes, attachmentsRes] = await Promise.all([
          tramitesClient.getChecklist(instanceId, tenantId),
          tramitesClient.getAttachments(instanceId, tenantId),
        ]);
        if (!cancelled) {
          setChecklist(checklistRes?.items ?? []);
          setAttachments(attachmentsRes ?? []);
        }
      } catch (e: unknown) {
        if (!cancelled) {
          // Camino propio: nunca en consulta (la bifurcación vive en `TramiteDetalleDocumentos`).
          const d = describirErrorDeSeccion(
            e,
            false,
            'No se pudieron cargar los documentos del trámite.',
            COPY_DOCUMENTOS_FUERA_DE_ALCANCE,
          );
          setError(d.mensaje);
          setFueraDeAlcance(d.fueraDeAlcance);
          setChecklist([]);
          setAttachments([]);
        }
      } finally {
        if (!cancelled) setLoading(false);
      }
    };
    void load();
    return () => {
      cancelled = true;
    };
  }, [instanceId, tenantId, reloadKey]);

  const satisfiedCount = checklist.filter((i) => i.satisfied).length;
  const checklistDocTipos = new Set(
    checklist.map((i) => i.docTipo?.toLowerCase()).filter(Boolean),
  );
  const vigentes = soloVigentes(attachments);
  const otrosAdjuntos = vigentes.filter(
    (a) => a.source !== 'system' && !checklistDocTipos.has(a.tipo.toLowerCase()),
  );
  // HU #15255 — solo Super Admin: cada anterior va dentro de la fila de su documento.
  const historial = useDocumentosAnteriores({
    instanceId,
    tenantId,
    adjuntos: attachments,
  });
  const reparto = repartirAnteriores(historial.anteriores, [
    ...checklist
      .filter((i) => i.docTipo)
      .map((i) => ({
        key: `req:${i.key}`,
        tipo: i.docTipo!,
        ids: vigentes.filter((a) => mismoDocTipo(a.tipo, i.docTipo)).map((a) => a.id),
      })),
    ...otrosAdjuntos.map((a) => ({ key: `adj:${a.id}`, tipo: a.tipo, ids: [a.id] })),
  ]);
  const verAnterior = (d: DocumentoAnterior) => void preview.open(d);
  const descargarAnterior = (d: DocumentoAnterior) => void preview.download(d);
  const anterioresDe = (key: string, nombre: string) =>
    reparto.porFila[key] ? (
      <DocumentosAnteriores
        anteriores={reparto.porFila[key]}
        nombre={nombre}
        onVer={verAnterior}
        onDescargar={descargarAnterior}
      />
    ) : null;
  const isEmpty =
    checklist.length === 0 && otrosAdjuntos.length === 0 && !historial.cargando && !historial.anteriores.length;

  if (loading) {
    return (
      <TarjetaDetalle titulo="Documentos del trámite">
        <SeccionCargando etiqueta="Cargando documentos del trámite" />
      </TarjetaDetalle>
    );
  }

  if (error) {
    return (
      <TarjetaDetalle titulo="Documentos del trámite">
        <SeccionError
          mensaje={error}
          sinReintento={fueraDeAlcance}
          onReintentar={() => setReloadKey((k) => k + 1)}
        />
      </TarjetaDetalle>
    );
  }

  if (isEmpty) {
    return (
      <TarjetaDetalle titulo="Documentos del trámite">
        <SeccionVacia mensaje="Este trámite no tiene requisitos ni documentos registrados." />
      </TarjetaDetalle>
    );
  }

  return (
    <div className="flex flex-col gap-4">
      <AvisoDocumentosAnteriores estado={historial} />
      <TarjetaDetalle
        titulo="Documentos del trámite"
        className="h-full"
        accion={
          <span className="shrink-0 text-xs font-semibold text-foreground">
            {satisfiedCount} de {checklist.length} requisitos cumplidos
          </span>
        }
      >
        {checklist.length === 0 ? (
          <SeccionVacia mensaje="Este trámite no tiene requisitos de documentos configurados." />
        ) : (
          <ul className="grid grid-cols-1 items-start gap-2 sm:grid-cols-2 lg:grid-cols-3" aria-label="Requisitos del trámite">
            {checklist.map((item) => {
              const attachment = findAttachmentByDocTipo(vigentes, item.docTipo);
              return (
                <RequisitoRow
                  key={item.key}
                  item={item}
                  attachment={attachment}
                  onDownload={(a) => void preview.download(a)}
                  anteriores={anterioresDe(`req:${item.key}`, item.label)}
                />
              );
            })}
          </ul>
        )}
      </TarjetaDetalle>

      {otrosAdjuntos.length > 0 ? (
        <TarjetaDetalle titulo="Otros adjuntos">
          <ul className="flex flex-col gap-2" aria-label="Otros adjuntos del trámite">
            {otrosAdjuntos.map((a) => (
              <AdjuntoRow
                key={a.id}
                attachment={a}
                onDownload={(att) => void preview.download(att)}
                anteriores={anterioresDe(`adj:${a.id}`, documentLabel(a.tipo))}
              />
            ))}
          </ul>
        </TarjetaDetalle>
      ) : null}

      {reparto.sinFila.length > 0 ? (
        <TarjetaDetalle titulo="Documentos anteriores sin fila vigente">
          <DocumentosAnterioresSinFila
            anteriores={reparto.sinFila}
            onVer={verAnterior}
            onDescargar={descargarAnterior}
          />
        </TarjetaDetalle>
      ) : null}

      {/* Fallo de una descarga directa: el visor no llega a abrirse, así que el aviso va aquí (mismo
          patrón que TramiteDetalleModal / TramiteDocumentosModal). */}
      {preview.doc === null && preview.error ? (
        <p className="text-xs" style={{ color: 'var(--destructive)' }} role="alert">
          {preview.error}
        </p>
      ) : null}

      <AttachmentPreview preview={preview} />
    </div>
  );
}
