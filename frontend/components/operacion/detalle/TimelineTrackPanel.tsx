'use client';

import { CampoValorInline } from './primitivos';
import { BotonDescargarPdf } from '@/components/atom/BotonDescargarPdf';
import { DETALLE_CARD, DETALLE_NAVY } from './detalle-visual';
import { usePermissions } from '@/hooks/usePermissions';
import { ETIQUETA_PUNTO_CLS, etiquetaKit } from "@flit/ui/StatusBadge";

const CARD = `${DETALLE_CARD} flex h-full flex-col p-5`;

export interface TimelineTrackNode {
  label: string;
  color: string;
  info: {
    gestor: string;
    correo: string;
    empresa: string;
    rol: string;
    fecha: string;
    extra?: string;
    /** Observación del paso (p. ej. el motivo de una anulación). Se muestra en fila propia, aparte de «Detalle». */
    observacion?: string;
    /** HU #15256 — rótulos propios del cambio de documento («Ejecutado por», «Motivo»). */
    gestorLabel?: string;
    observacionLabel?: string;
  };
  /**
   * Bug #14604 — «documento actualizado por el administrador»: qué documento cambió y los archivos nuevo
   * y anterior, cada uno con «Ver» cuando el panel recibe {@link TimelineTrackPanelProps.onVerDocumento}.
   */
  documento?: TimelineDocumento;
  /** El hito vigente (el último estado del trámite) se marca con la etiqueta "Vigente". */
  isActive?: boolean;
  /** True cuando el nodo es un cambio de estado. El evento administrativo no lo es. */
  esEstado?: boolean;
  /**
   * Epoch ms del hito, SOLO para que quien combine nodos de varias fuentes (estado + eventos) pueda
   * intercalarlos en orden cronológico real — ver `mergeTimelineNodesByTimestamp` en
   * `timeline-mappers.ts`. El panel no lo lee ni lo pinta.
   */
  timestamp?: number;
}

/** Bug #14604 — archivo abrible desde la línea de tiempo (adjunto del mismo trámite). */
export interface TimelineArchivo {
  id: string;
  filename: string;
  tipo: string;
  /** HU #15255 — versión anterior: se abre por los endpoints de versiones. */
  esVersion?: boolean;
}

export interface TimelineDocumento {
  /** Nombre legible del tipo, p. ej. «Improntas». */
  tipoLabel: string;
  /** Ausente si ese archivo ya no es el vigente y quien mira no es Super Admin. */
  nuevo?: TimelineArchivo;
  anterior?: TimelineArchivo;
}

export interface TimelineTrackPanelProps {
  title: string;
  nodes: TimelineTrackNode[];
  emptyMessage?: string;
  /** Bug #14604 — abre un archivo de la línea de tiempo en el visor. Sin él, los archivos se listan sin «Ver». */
  onVerDocumento?: (archivo: TimelineArchivo) => void;
  /**
   * Épica #14781 — pide el PDF del tracking y dispara la descarga. Sin él no hay botón. Si lanza, el
   * panel muestra el mensaje del error; el llamador NO lo pasa cuando la línea de tiempo no cargó.
   */
  onDescargarPdf?: () => Promise<string | void>;
  /** Si la línea de tiempo no cargó, en vez del botón se informa por qué no hay descarga. */
  motivoSinDescarga?: string;
}

/**
 * Línea de tiempo vertical — rediseño del track horizontal con scroll que usaba el mockup
 * `DetalleTramiteModal`/`TimelineTrack`.
 *
 * <p><b>Por qué se abandonó el track horizontal.</b> Cada hito era un punto con su etiqueta debajo
 * en una sola línea (`whitespace-nowrap`, sin `overflow-hidden`): con pocos hitos se leía bien,
 * pero con muchos —varios "Reenvío de validación · Comprador" seguidos, por ejemplo— las etiquetas
 * se desbordaban de su columna y se superponían con las del vecino. No era un bug de un caso
 * límite: es la forma que tiene un track horizontal de fallar en cuanto el contenido no cabe.</p>
 *
 * <p><b>Por qué carril vertical y no otro ajuste del track.</b> Truncar las etiquetas escondía
 * justo el dato que este panel existe para mostrar (quién, qué correo, qué empresa). El patrón de
 * carril vertical con una tarjeta por evento ya está probado en FLIT —el Historial de
 * `TramiteTrackingModal`— y no tiene techo: cada evento es su propia tarjeta, nunca compite por
 * ancho con el de al lado, y la lista simplemente crece hacia abajo. Sin scroll interno propio a
 * propósito: el modal contenedor (`DETALLE_SHEET_CLASS`) ya scrollea de punta a punta, y un
 * `max-h` + `overflow-y-auto` aquí dentro solo agregaba una SEGUNDA barra de scroll superpuesta a
 * la del modal — confuso, no una mejora.</p>
 *
 * <p><b>Por qué ya no hay selección máster/detalle.</b> El track horizontal mostraba el detalle de
 * UN hito a la vez (el que estuviera enfocado); los demás quedaban reducidos a un punto mudo. Con
 * el carril vertical todos los hitos muestran su información completa siempre: es más información
 * en pantalla, pero es exactamente la que el panel promete, y evita depender de hover/click para
 * revelarla.</p>
 */
export function TimelineTrackPanel({ title, nodes, emptyMessage, onVerDocumento, onDescargarPdf, motivoSinDescarga }: TimelineTrackPanelProps) {
  const cabecera = (
    <div className="mb-4 flex shrink-0 flex-wrap items-start justify-between gap-x-3 gap-y-2">
      <h4 className="min-w-0 text-sm font-bold" style={{ color: 'var(--di-heading)' }}>
        {title}
      </h4>
      {onDescargarPdf ? (
        <BotonDescargarPdf onDescargar={onDescargarPdf} ariaLabel={`Descargar PDF de ${title}`} />
      ) : motivoSinDescarga ? (
        <p className="text-xs text-muted-foreground" role="status">
          {motivoSinDescarga}
        </p>
      ) : null}
    </div>
  );

  if (nodes.length === 0) {
    return (
      <div className={CARD}>
        {cabecera}
        <p className="text-xs opacity-70">{emptyMessage ?? 'Sin eventos registrados todavía.'}</p>
      </div>
    );
  }

  return (
    <div className={CARD}>
      {cabecera}
      <ol aria-label={title} className="relative space-y-4 py-1 pl-5">
        {nodes.map((n, i) => (
          <li key={`${n.label}-${i}`} className="relative">
            {/* Carril: punto de color propio del hito + línea de conexión hacia el siguiente. El
                color ya trae semántica de estado (verde/azul/rojo…) desde los mappers; "Vigente"
                se dice con texto, no solo con el punto, para no depender solo de color. */}
            <span
              className="absolute -left-5 top-1.5 h-3 w-3 rounded-full"
              // Propuesta: el carril de actividad lleva un solo color (azul de acción con halo) y el
              // hito vigente en turquesa; el estado ya lo dice el texto de cada tarjeta.
              style={
                n.isActive
                  ? {
                      background: 'var(--color-flit-tech)',
                      boxShadow: '0 0 0 4px color-mix(in srgb, var(--color-flit-tech) 25%, transparent)',
                    }
                  : { background: 'var(--di-action)', boxShadow: '0 0 0 4px var(--di-accent-soft)' }
              }
              aria-hidden="true"
            />
            {i < nodes.length - 1 ? (
              <span
                className="absolute -left-[13px] top-6 bottom-[-16px] w-px bg-[var(--di-divider)]"
                aria-hidden="true"
              />
            ) : null}

            <div className="rounded-xl border border-[var(--di-border)] bg-[var(--di-surface-elevated)] p-3">
              <div className="mb-2 flex flex-wrap items-center gap-2">
                <p className="text-xs font-bold" style={{ color: DETALLE_NAVY }}>
                  {n.label}
                </p>
                {n.isActive ? (
                  <span {...etiquetaKit('success')}>
                    <span className={ETIQUETA_PUNTO_CLS} aria-hidden="true" />
                    Vigente
                  </span>
                ) : null}
              </div>
              <dl className="grid grid-cols-1 gap-x-6 gap-y-1.5 sm:grid-cols-2">
                <CampoValorInline campo={n.info.gestorLabel ?? 'Gestor'} valor={n.info.gestor} />
                <CampoValorInline campo="Correo" valor={n.info.correo} />
                <CampoValorInline campo="Empresa" valor={n.info.empresa} />
                <CampoValorInline campo="Rol" valor={n.info.rol} />
                <CampoValorInline campo="Fecha y hora" valor={n.info.fecha} />
                {n.info.extra ? (
                  <CampoValorInline campo="Detalle" valor={n.info.extra} className="sm:col-span-2" />
                ) : null}
                {n.info.observacion ? (
                  <CampoValorInline campo={n.info.observacionLabel ?? 'Observación'} valor={n.info.observacion} className="sm:col-span-2" />
                ) : null}
              </dl>
              {n.documento ? (
                <DocumentoActualizadoBloque documento={n.documento} onVer={onVerDocumento} />
              ) : null}
            </div>
          </li>
        ))}
      </ol>
    </div>
  );
}

/**
 * Bug #14604 — qué documento se actualizó y con qué archivo: el nuevo y el que estaba antes, ambos
 * abribles en el visor. Sin archivo anterior (primera carga de ese tipo) se dice explícitamente.
 */
function DocumentoActualizadoBloque({
  documento,
  onVer,
}: {
  documento: TimelineDocumento;
  onVer?: (archivo: TimelineArchivo) => void;
}) {
  // HU #15255 — solo el Super Admin sabe de la versión anterior; para el resto la fila no existe.
  const { isSuperAdmin } = usePermissions();
  const fila = (rotulo: string, archivo: TimelineArchivo | undefined, vacio: string) => (
    <div className="flex flex-wrap items-center gap-x-2 gap-y-1 text-xs">
      <span className="min-w-[7.5rem] opacity-70">{rotulo}</span>
      {archivo ? (
        <>
          <span className="min-w-0 break-all font-medium" style={{ color: DETALLE_NAVY }}>
            {archivo.filename}
          </span>
          {onVer ? (
            <button
              type="button"
              onClick={() => onVer(archivo)}
              className="rounded-lg border border-[var(--di-border)] px-2 py-0.5 text-[11px] font-semibold text-[var(--di-action)] hover:bg-[var(--di-accent-soft)]"
              aria-label={`Ver ${rotulo.toLowerCase()} ${archivo.filename}`}
            >
              Ver
            </button>
          ) : null}
        </>
      ) : (
        <span className="italic opacity-70">{vacio}</span>
      )}
    </div>
  );
  return (
    <div className="mt-2 space-y-1.5 rounded-lg border border-[var(--di-border)] bg-[var(--di-surface)] p-2.5">
      <div className="flex flex-wrap items-center gap-x-2 text-xs">
        <span className="min-w-[7.5rem] opacity-70">Documento</span>
        <span className="font-bold" style={{ color: DETALLE_NAVY }}>
          {documento.tipoLabel}
        </span>
      </div>
      {fila('Archivo nuevo', documento.nuevo, 'Ya no es el vigente')}
      {isSuperAdmin ? fila('Archivo anterior', documento.anterior, 'No había un archivo anterior') : null}
    </div>
  );
}
