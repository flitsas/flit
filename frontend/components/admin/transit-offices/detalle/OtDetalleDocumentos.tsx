"use client";

import { resolverVisorUrl } from "@/lib/documents/visor-url";
import { useCallback, useEffect, useState, type ComponentType } from "react";
import { Icono } from "@flit/ui/Icono";
import { iconoComo } from "@flit/ui/iconoComo";
import { UiStateBoundary, type UiStatus } from "@/components/admin/UiStateBoundary";
import { useToast } from "@/components/admin/Toast";
import { DocumentPreviewModal } from "@/components/shared/DocumentPreviewModal";
import { AvisoDocumentoFinal } from "@/components/shared/AvisoDocumentoFinal";
import { AvisoConsolidadoHistorico } from "@/components/shared/AvisoConsolidadoHistorico";
import { AvisoMaestroRadicado } from "@/components/shared/AvisoMaestroRadicado";
import { AvisoFalloRegeneracion } from "@/components/shared/AvisoFalloRegeneracion";
import {
  entregarOtConsolidado,
  fetchOtAttachmentPreviewUrl,
  fetchOtDocuments,
  generarOtConsolidadoMaestro,
} from "@/lib/api/admin-ot";
import { esDocumentoDefinitivo } from "@/lib/tramites/consolidado-entrega";
import {
  nombreConsolidadoRespaldo,
  esEntregaRadicadaFija,
  mensajeEntregaOtFallida,
  resolverFuenteMaestroOt,
} from "@/lib/tramites/consolidado-entrega-ot";
import {
  detectarFalloRegeneracion,
  vigenciaTrasApertura,
  type FalloRegeneracionConsolidado,
} from "@/lib/tramites/fallo-regeneracion-consolidado";
import type {
  ConsolidadoVigencia,
  GenerarConsolidadoResult,
} from "@/lib/api/types/procedure-runtime";
import { downloadFile } from "@/lib/api/download";
import type { OtApiScope, OtProcedureAttachment } from "@/lib/api/admin-ot";
import { OtVacio } from "./OtDetallePrimitivos";
import { OT_BLUE, OT_GREEN } from "./ot-detalle-visual";

import { formatFechaHora } from "@/lib/format/date";
import { COPY } from "@/lib/copy/copy-catalog";
import { soloVigentes } from "@/lib/documents/vigencia";
import { repartirAnteriores, type DocumentoAnterior } from "@/lib/documents/versiones";
import {
  AvisoDocumentosAnteriores,
  DocumentosAnteriores,
  DocumentosAnterioresSinFila,
  useDocumentosAnteriores,
} from "@/components/shared/DocumentosAnteriores";
import { tramitesClient } from "@/lib/api/tramites-client";
import { guardarBlob } from "@/lib/guardar-blob";
import { documentLabel } from "@/lib/tramites/document-labels";
export interface OtDetalleDocumentosProps {

  /** ID del trámite de cliente OT. */
  procedureId: string;
  /** HU #15255 — compañía del trámite: las versiones anteriores la exigen en `X-Tenant-Id`. */
  clientTenantId?: string;
  scope?: OtApiScope;
  /** Si es true el OT no puede reconstruir el consolidado (solo ver documentos). */
  readOnly?: boolean;
  /**
   * HU #12787 (AC2) — ISO UTC de la radicación Quipux del trámite. Si no es null, la vista de solo
   * lectura sirve el maestro radicado tal cual y no lo regenera.
   */
  quipuxRadicadoEn?: string | null;
  /** HU #12787 (AC2) — adjunto maestro que se radicó; se abre por la ruta de documentos. */
  quipuxMaestroAttachmentId?: string | null;
  /**
   * HU #12793 — vigencia del consolidado maestro del trámite (HU #12791). `null`/omitido = backend
   * sin el campo: no se pinta indicador (salvo radicado en read-only, AC3).
   */
  consolidadoMaestro?: ConsolidadoVigencia | null;
  /** Bug #14912 — radicado y placa del trámite: arman el nombre de respaldo del consolidado. */
  referenceNumber?: string | null;
  placa?: string | null;
  /**
   * HU #15125 — `true` cuando el consolidado maestro es histórico (devolución de estado aprobada).
   * El archivo se conserva pero ya no es el documento vigente.
   */
  consolidadoMaestroHistorico?: boolean | null;
}

function formatSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(0)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}

function formatDate(iso: string): string {
  try {
    return formatFechaHora(new Date(iso));
  } catch {
    return iso;
  }
}

/** Botón de icono de la tarjeta de documento. */
function AccionDoc({
  icon: Icon,
  label,
  onClick,
  disabled,
  title,
  blanco,
}: {
  icon: ComponentType<{ className?: string }>;
  label: string;
  onClick: () => void;
  disabled?: boolean;
  title?: string;
  /** Sobre la tarjeta azul del consolidado el icono va en blanco. */
  blanco?: boolean;
}) {
  return (
    <button
      type="button"
      onClick={onClick}
      disabled={disabled}
      title={title ?? label}
      aria-label={label}
      className={`grid h-7 w-7 place-items-center rounded-lg border transition disabled:opacity-50 ${
        blanco ? "border-white/40 text-white" : "border-border hover:bg-flit-brand/10"
      }`}
      style={blanco ? undefined : { color: OT_BLUE }}
    >
      <Icon className="h-3.5 w-3.5" aria-hidden="true" />
    </button>
  );
}

/**
 * Acordeón «Documentos del Trámite» (HU #12061).
 *
 * Sustituye a la tabla de cuatro columnas por la rejilla de tarjetas del prototipo, con el
 * consolidado del expediente destacado en azul al final. Es la misma funcionalidad —previsualizar,
 * descargar, ver y reconstruir el consolidado— servida por los mismos endpoints; lo que cambia es
 * la forma.
 *
 * El sello verde de «revisado» es local a la sesión y no viaja a ninguna parte: marca lo que el
 * revisor ya abrió durante esta consulta, que en un expediente de once documentos es la diferencia
 * entre saber por dónde iba y volver a empezar.
 */
export function OtDetalleDocumentos({
  procedureId,
  clientTenantId,
  scope,
  readOnly = false,
  quipuxRadicadoEn = null,
  quipuxMaestroAttachmentId = null,
  consolidadoMaestro = null,
  referenceNumber = null,
  placa = null,
  consolidadoMaestroHistorico = null,
}: OtDetalleDocumentosProps) {
  const { show } = useToast();
  const [status, setStatus] = useState<UiStatus>("loading");
  const [attachments, setAttachments] = useState<OtProcedureAttachment[]>([]);
  const [consolidadoActing, setConsolidadoActing] = useState(false);
  const [revisados, setRevisados] = useState<Set<string>>(new Set());

  const [previewItem, setPreviewItem] = useState<(OtProcedureAttachment & { esVersion?: boolean }) | null>(null);
  const [previewUrl, setPreviewUrl] = useState<string | null>(null);
  /** Bug #14912 — URL propia del API para el PDF del consolidado (preview-url `visorUrl`). */
  const [previewVisorUrl, setPreviewVisorUrl] = useState<string | null>(null);
  const [previewLoading, setPreviewLoading] = useState(false);
  const [previewError, setPreviewError] = useState<string | null>(null);
  /** HU #12787 (AC3) — el consolidado abierto es el definitivo del trámite (estado final). */
  const [previewDefinitivo, setPreviewDefinitivo] = useState(false);
  /** HU #12787 (AC2) — el consolidado abierto es el maestro radicado en Quipux (fecha ISO). */
  const [previewRadicadoEn, setPreviewRadicadoEn] = useState<string | null>(null);
  /**
   * HU #12793 — vigencia refrescada en local tras abrir/reconstruir el maestro. Se ata a la prop de
   * la que partió (`base`): si el padre trae una vigencia nueva, esa gana sin necesidad de efecto.
   */
  const [vigenciaLocal, setVigenciaLocal] = useState<{
    base: ConsolidadoVigencia | null;
    valor: ConsolidadoVigencia;
  } | null>(null);
  const vigenciaMaestro =
    vigenciaLocal && vigenciaLocal.base === consolidadoMaestro
      ? vigenciaLocal.valor
      : consolidadoMaestro;
  /** HU #12793 (AC3) — solo en read-only la radicación fija el maestro («maestro radicado, fijo»). */
  const radicadoIndicador = readOnly ? quipuxRadicadoEn?.trim() || null : null;

  /**
   * HU #12799 (AC3) — fallo de la última regeneración del maestro (`regenerado: false` + aviso
   * `consolidado_maestro: …`). Solo se conoce por la respuesta de abrir/actualizar: se limpia con la
   * siguiente respuesta sin fallo. En el maestro radicado (read-only, fijo) no aplica.
   */
  const [falloMaestro, setFalloMaestro] = useState<FalloRegeneracionConsolidado | null>(null);

  const refrescarVigencia = (
    res: Pick<GenerarConsolidadoResult, "regenerado" | "modo" | "avisosCascada">,
  ) => {
    setFalloMaestro(detectarFalloRegeneracion(res));
    const nueva = vigenciaTrasApertura(vigenciaMaestro, res, new Date());
    if (nueva) setVigenciaLocal({ base: consolidadoMaestro, valor: nueva });
  };
  const falloVisible = radicadoIndicador ? null : falloMaestro;

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setStatus("loading");
      try {
        const result = await fetchOtDocuments(procedureId, scope);
        if (signal?.aborted) return;
        const list = result.data ?? [];
        setAttachments(list);
        setStatus(list.length === 0 ? "empty" : "ready");
      } catch {
        if (!signal?.aborted) setStatus("error");
      }
    },
    [procedureId, scope],
  );

  useEffect(() => {
    const c = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga inicial vía API con AbortController
    void load(c.signal);
    return () => c.abort();
  }, [load]);

  // HU #15255 — solo Super Admin (la sección no existe para el organismo).
  const historial = useDocumentosAnteriores({
    instanceId: clientTenantId ? procedureId : null,
    tenantId: clientTenantId,
    adjuntos: attachments,
  });
  const vigentes = soloVigentes(attachments);
  const reparto = repartirAnteriores(
    historial.anteriores,
    vigentes.map((a) => ({ key: a.id, tipo: a.tipo, ids: [a.id] })),
  );
  const comoAdjunto = (d: DocumentoAnterior) => ({
    id: d.id,
    tipo: d.tipo,
    filename: d.filename,
    mimetype: d.mimetype,
    sizeBytes: 0,
    sha256: "",
    source: "user",
    uploadedAt: d.uploadedAt,
    esVersion: d.esVersion,
  });
  const verAnterior = (d: DocumentoAnterior) => void handlePreview(comoAdjunto(d));
  const descargarAnterior = (d: DocumentoAnterior) => void handleDownload(comoAdjunto(d));

  const handlePreview = async (
    item: OtProcedureAttachment & { esVersion?: boolean },
    definitivo = false,
    radicadoEn: string | null = null,
  ) => {
    setRevisados((prev) => new Set(prev).add(item.id));
    setPreviewDefinitivo(definitivo);
    setPreviewRadicadoEn(radicadoEn);
    setPreviewItem(item);
    setPreviewUrl((prev) => {
      if (prev) URL.revokeObjectURL(prev);
      return null;
    });
    setPreviewVisorUrl(null);
    setPreviewError(null);
    setPreviewLoading(true);
    try {
      const result: { url: string; filename?: string | null; visorUrl?: string | null } = item.esVersion
        ? await tramitesClient.fetchDocumentoVersionPreviewUrl(procedureId, item.id, clientTenantId)
        : await fetchOtAttachmentPreviewUrl(procedureId, item.id, scope);
      // Bug #14912 — nombre del servidor para consolidado/maestro (p. ej. el maestro radicado, que
      // se abre por id sin pasar por la entrega).
      const nombreServidor = result.filename;
      if (nombreServidor && (item.tipo === "consolidado" || item.tipo === "consolidado_maestro")) {
        setPreviewItem((prev) => (prev && prev.id === item.id ? { ...prev, filename: nombreServidor } : prev));
      }
      const visorResuelta = resolverVisorUrl(result.visorUrl);
      if (visorResuelta) {
        // El API entrega el PDF con su nombre: el visor abre esa URL directo, sin bajar el blob.
        setPreviewVisorUrl(visorResuelta);
        setPreviewUrl(visorResuelta);
        return;
      }
      // El file-manager sirve el objeto como binary/octet-stream sin Content-Disposition, por lo que
      // un <iframe> con la URL directa fuerza descarga. Re-empaquetamos los bytes como Blob con el
      // mimetype real para forzar el render inline en el navegador (S3 permite CORS GET).
      const blob = await fetch(result.url).then((r) => {
        if (!r.ok) throw new Error(String(r.status));
        return r.blob();
      });
      const typed = item.mimetype ? new Blob([blob], { type: item.mimetype }) : blob;
      setPreviewUrl(URL.createObjectURL(typed));
    } catch {
      setPreviewError("No se pudo obtener la URL de previsualización. Descarga el archivo.");
    } finally {
      setPreviewLoading(false);
    }
  };

  const closePreview = () => {
    setPreviewUrl((prev) => {
      if (prev) URL.revokeObjectURL(prev);
      return null;
    });
    setPreviewItem(null);
    setPreviewVisorUrl(null);
    setPreviewError(null);
    setPreviewDefinitivo(false);
    setPreviewRadicadoEn(null);
  };

  const handleDownload = async (item: OtProcedureAttachment & { esVersion?: boolean }) => {
    setRevisados((prev) => new Set(prev).add(item.id));
    try {
      if (item.esVersion) {
        const { blob, filename } = await tramitesClient.downloadDocumentoVersion(
          procedureId,
          item.id,
          clientTenantId,
          item.filename,
        );
        guardarBlob(blob, filename);
        return;
      }
      await downloadFile(
        `/api/v1/admin/ot/client-procedures/${procedureId}/documents/${item.id}/download`,
        {
          query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
          fallbackFilename: item.filename,
        },
      );
    } catch {
      show("No se pudo descargar el archivo.", "error");
    }
  };

  const handleConsolidado = async (force = false) => {
    // HU #14207 / Feature #10701 — CTA único «Ver consolidado». Sin force el backend regenera solo
    // si la marca de vigencia lo pide (cambio de docs/datos invalida vía ConsolidadoVigenciaTracker).
    // `force=true` solo desde «Reintentar» del aviso de fallo. En QX read-only: solo entrega/ver.
    setConsolidadoActing(true);
    try {
      if (!readOnly) {
        // El consolidado maestro es el expediente completo: el 100% de los documentos cargados y
        // generados del trámite, ordenados por la matriz documental.
        const res = await generarOtConsolidadoMaestro(procedureId, scope, force);
        if (res.regenerado) show("Consolidado generado.", "success");
        refrescarVigencia(res);
        void load();
        await handlePreview({
          id: res.document.attachmentId,
          tipo: res.document.tipo,
          filename:
            res.document.filename ||
            nombreConsolidadoRespaldo("consolidado_maestro", referenceNumber, placa),
          mimetype: "application/pdf",
          sizeBytes: 0,
          sha256: res.document.sha256,
          source: "system",
          uploadedAt: "",
        });
        return;
      }
      // HU #12787 (AC1/AC3) — en modo QX read-only el maestro ya NO se toma del adjunto de
      // `GET …/documents` (puede estar desactualizado): se pide a la ruta de entrega OT, que lo
      // reconstruye solo si la bandera está abajo y en estado final sirve el definitivo.
      await abrirMaestroReadOnly();
    } catch (e: unknown) {
      show(mensajeEntregaOtFallida(e), "error");
    } finally {
      setConsolidadoActing(false);
    }
  };

  /**
   * HU #12787 — abre por la ruta de entrega OT el consolidado pedido (maestro por defecto; el del
   * wizard si la fila es `consolidado`). Lanza si la entrega falla: el llamador decide el aviso.
   */
  const abrirEntregaReadOnly = async (
    tipo: "consolidado_maestro" | "consolidado",
    soloLectura = false,
    radicadoEn: string | null = null,
  ) => {
    const res = await entregarOtConsolidado(
      procedureId,
      scope,
      soloLectura ? { tipo, soloLectura: true } : { tipo },
    );
    if (tipo === "consolidado_maestro") refrescarVigencia(res);
    // `modo: "radicado_fijo"` — el backend sirvió el maestro radicado tal cual: se presenta como la
    // versión radicada aunque la fila no traiga la fecha en `radicadoEn` (se toma la del trámite).
    const radicadoVisor = esEntregaRadicadaFija(res)
      ? radicadoEn ?? (quipuxRadicadoEn?.trim() || null)
      : radicadoEn;
    await handlePreview(
      {
        id: res.document.attachmentId,
        tipo: res.document.tipo,
        filename:
          res.document.filename || nombreConsolidadoRespaldo(tipo, referenceNumber, placa),
        mimetype: "application/pdf",
        sizeBytes: 0,
        sha256: res.document.sha256,
        source: "system",
        uploadedAt: "",
      },
      esDocumentoDefinitivo(res),
      radicadoVisor,
    );
  };

  /**
   * HU #12787 (AC2, «maestro radicado, fijo») — maestro en solo lectura. Radicado con adjunto
   * conocido ⇒ ese adjunto por la ruta de documentos, SIN llamar a la entrega (que podría
   * regenerar). Radicado sin adjunto ⇒ entrega con `soloLectura`. No radicado ⇒ AC1.
   */
  const abrirMaestroReadOnly = async () => {
    const fuente = resolverFuenteMaestroOt({ quipuxRadicadoEn, quipuxMaestroAttachmentId });
    if (fuente.via === "adjunto_radicado") {
      const listado = attachments.find((a) => a.id === fuente.attachmentId);
      await handlePreview(
        listado ?? {
          id: fuente.attachmentId,
          tipo: "consolidado_maestro",
          filename: nombreConsolidadoRespaldo("consolidado_maestro", referenceNumber, placa),
          mimetype: "application/pdf",
          sizeBytes: 0,
          sha256: "",
          source: "system",
          uploadedAt: "",
        },
        false,
        fuente.radicadoEn,
      );
      return;
    }
    await abrirEntregaReadOnly(
      "consolidado_maestro",
      fuente.params.soloLectura === true,
      fuente.radicadoEn,
    );
  };

  /**
   * HU #12787 (AC1) — en read-only, previsualizar la fila del consolidado (maestro o wizard) también
   * pasa por la entrega: la fila de `GET …/documents` puede ser el PDF antiguo.
   */
  const previsualizarFila = async (att: OtProcedureAttachment) => {
    if (readOnly && (att.tipo === "consolidado_maestro" || att.tipo === "consolidado")) {
      try {
        if (att.tipo === "consolidado_maestro") await abrirMaestroReadOnly();
        else await abrirEntregaReadOnly(att.tipo);
      } catch (e: unknown) {
        show(mensajeEntregaOtFallida(e), "error");
      }
      return;
    }
    await handlePreview(att);
  };

  // Solo sobre el maestro abierto (no sobre otro adjunto ni el consolidado del wizard).
  const falloEnVisor =
    falloVisible && previewItem?.tipo === "consolidado_maestro" && !previewRadicadoEn
      ? falloVisible
      : null;

  return (
    <>
      <DocumentPreviewModal
        open={!!previewItem}
        onClose={closePreview}
        title={previewItem?.filename ?? "Previsualización"}
        mimetype={previewItem?.mimetype ?? null}
        url={previewUrl}
        loading={previewLoading}
        error={previewError}
        onDownload={previewItem ? () => void handleDownload(previewItem) : undefined}
        // Bug #14912 — el consolidado se abre en otra pestaña (el navegador lo guardaría con un
        // GUID): el aviso de esta pantalla ofrece «Descargar» con el nombre del servidor.
        descargaEnAviso={previewItem?.tipo === "consolidado_maestro" || previewItem?.tipo === "consolidado"}
        visorUrl={previewVisorUrl}
        notice={
          previewRadicadoEn || previewDefinitivo || falloEnVisor ? (
            <div className="space-y-2">
              {previewRadicadoEn ? <AvisoMaestroRadicado radicadoEn={previewRadicadoEn} /> : null}
              {previewDefinitivo ? <AvisoDocumentoFinal /> : null}
              {/* HU #12799 — el visor tapa la página: el aviso también va sobre el PDF servido. */}
              {falloEnVisor ? (
                <AvisoFalloRegeneracion
                  fallo={falloEnVisor}
                  generadoEn={vigenciaMaestro?.generadoEn ?? null}
                />
              ) : null}
            </div>
          ) : undefined
        }
      />

      <div className="space-y-3" data-testid="ot-detalle-documentos">
        {/* HU #15125 — aviso de consolidado histórico: devolución de estado aprobada. */}
        {consolidadoMaestroHistorico ? <AvisoConsolidadoHistorico /> : null}
        {/* HU #12799 (AC3) — aviso de fallo con la fecha del maestro que sí está disponible.
            «Reintentar» es la misma acción del contenedor: reconstruir (o, en read-only, volver a
            pedir la entrega, que regenera si la bandera sigue abajo). El rótulo de vigencia
            (HU #12793) se retiró por decisión de producto. */}
        {falloVisible ? (
          <AvisoFalloRegeneracion
            fallo={falloVisible}
            generadoEn={vigenciaMaestro?.generadoEn ?? null}
            onReintentar={() => void handleConsolidado(!readOnly)}
            reintentando={consolidadoActing}
          />
        ) : null}
        {/* El consolidado NO puede quedar dentro del guardián de estado: con el expediente vacío
            este pinta su mensaje en lugar de los hijos, y precisamente entonces —cuando no hay
            adjuntos— el organismo sigue necesitando poder abrir o reconstruir el consolidado. */}
        {status === "loading" || status === "error" ? (
          <UiStateBoundary
            status={status}
            errorMessage="Error al cargar los documentos del trámite."
            onRetry={() => void load()}
            skeletonRows={4}
          >
            <span />
          </UiStateBoundary>
        ) : (
          <>
            {attachments.length === 0 ? (
              <OtVacio mensaje="Este trámite no tiene documentos adjuntos." />
            ) : null}
            <AvisoDocumentosAnteriores estado={historial} />
            <DocumentosAnterioresSinFila
              anteriores={reparto.sinFila}
              onVer={verAnterior}
              onDescargar={descargarAnterior}
            />
            <ul className="grid list-none grid-cols-1 items-start gap-3 p-0 sm:grid-cols-2 lg:grid-cols-3">
            {vigentes.map((att) => (
              <li key={att.id} className="flex flex-col gap-2 rounded-xl border border-border px-3 py-2">
                <div className="flex items-center gap-2">
                {revisados.has(att.id) ? (
                  <span
                    className="grid h-5 w-5 shrink-0 place-items-center rounded-full"
                    style={{ background: OT_GREEN }}
                    title="Revisado en esta consulta"
                  >
                    <Icono nombre="check" className="h-3 w-3 text-white" />
                    <span className="sr-only">Revisado</span>
                  </span>
                ) : (
                  <span className="h-5 w-5 shrink-0" aria-hidden="true" />
                )}
                <span className="min-w-0 flex-1">
                  <span
                    className="block truncate text-xs font-semibold"
                    style={{ color: OT_BLUE }}
                    title={att.filename}
                  >
                    {att.filename}
                  </span>
                  <span className="block truncate text-[10px] opacity-60">
                    {[att.tipo, formatSize(att.sizeBytes), att.uploadedAt && formatDate(att.uploadedAt)]
                      .filter(Boolean)
                      .join(" · ")}
                  </span>
                </span>
                <span className="flex shrink-0 items-center gap-1.5">
                  <AccionDoc
                    icon={iconoComo("ojo")}
                    label={`Previsualizar ${att.filename}`}
                    onClick={() => void previsualizarFila(att)}
                  />
                  <AccionDoc
                    icon={iconoComo("nube-bajar")}
                    label={`Descargar ${att.filename}`}
                    onClick={() => void handleDownload(att)}
                  />
                </span>
                </div>
                <DocumentosAnteriores
                  anteriores={reparto.porFila[att.id]}
                  nombre={documentLabel(att.tipo)}
                  onVer={verAnterior}
                  onDescargar={descargarAnterior}
                />
              </li>
            ))}

            {/* El consolidado no es un adjunto más: es el expediente entero en un PDF, y por eso el
                prototipo lo destaca en azul al final de la rejilla. */}
            <li
              className="flex items-center gap-2 rounded-xl border px-3 py-2"
              style={{ background: OT_BLUE, borderColor: OT_BLUE }}
            >
              <span className="h-5 w-5 shrink-0" aria-hidden="true" />
              <span className="min-w-0 flex-1 truncate text-xs font-semibold text-white">
                {consolidadoActing ? "Abriendo el consolidado…" : "Consolidado de documentos"}
              </span>
              <span className="flex shrink-0 items-center gap-1.5">
                {/* HU #14207 — un solo CTA; force solo vía Reintentar del aviso de fallo. */}
                <AccionDoc
                  blanco
                  icon={iconoComo("ojo")}
                  label={COPY.A12}
                  title="Muestra el consolidado del expediente; lo genera si aún no está o si cambió el trámite"
                  disabled={consolidadoActing}
                  onClick={() => void handleConsolidado()}
                />
              </span>
            </li>
            </ul>
          </>
        )}
      </div>
    </>
  );
}
