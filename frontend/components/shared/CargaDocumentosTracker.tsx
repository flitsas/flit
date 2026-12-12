'use client';

import { createContext, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { Modal } from '@/components/atom/Modal';
import { useCargaDocumentosLoteActual, type UseCargaDocumentosLoteActual } from '@/hooks/useCargaDocumentosLoteActual';
import { useCargaDocumentosMinimizado } from '@/hooks/useCargaDocumentosMinimizado';
import { useHayAvisoDescarga } from './LoteDescargaTracker';
import { RevisionCargaModal } from './RevisionCargaModal';
import { CargaDocumentosAlertCard, IconoCarga, textoEstadoCarga, toneCarga } from './CargaDocumentosAlertCard';
import {
  estaProcesando,
  porcentajeAvance,
  TEXTO_CONFIRMAR_CUERPO,
  TEXTO_CONFIRMAR_TITULO,
  TITULO_TARJETA_CARGA,
} from '@/lib/tramites/carga-documentos/lote';

/**
 * Épica #14676 · HU 5.4 — seguimiento global del lote de carga de documentos, montado por el `Shell` junto al
 * de la descarga masiva para que la tarjeta se vea en cualquier pantalla de Trámites y sobreviva a navegar y
 * a recargar (el lote activo se recupera con `GET /lotes/activo`).
 *
 * `useMostrarCargaDocumentos()` es el punto de enganche: el listado lo llama con el lote recién enviado o con
 * el que se retoma tras un 409 `lote_activo`. `useRevisionCarga()` deja listo el punto de la HU 5.5: «Revisar»
 * solo fija `loteEnRevision`; la ventana «Revisa antes de cargar» (HU 5.5, `RevisionCargaModal`) se monta en `CargaDocumentosTracker`. Fuera del provider ambos son
 * no-op.
 *
 * Uso de ejemplo:
 *   <CargaDocumentosTrackerProvider habilitado={puedeCargarDocumentos}>
 *     <SuiteShell overlay={<CargaDocumentosTracker />}>{pagina}</SuiteShell>
 *   </CargaDocumentosTrackerProvider>
 *   // en el listado: const { mostrarLote } = useMostrarCargaDocumentos(); mostrarLote(loteId, tenantId);
 */

export interface AccionesCargaDocumentos {
  mostrarLote: (loteId: string, tenantId?: string) => void;
}

export interface RevisionCargaDocumentos {
  /** Lote cuya revisión se pidió abrir con «Revisar»; null si ninguno. */
  loteEnRevision: string | null;
  cerrarRevision: () => void;
}

const SIN_ACCIONES: AccionesCargaDocumentos = { mostrarLote: () => undefined };
const SIN_REVISION: RevisionCargaDocumentos = { loteEnRevision: null, cerrarRevision: () => undefined };

const AccionesCtx = createContext<AccionesCargaDocumentos>(SIN_ACCIONES);
const RevisionCtx = createContext<RevisionCargaDocumentos>(SIN_REVISION);
const EstadoCtx = createContext<UseCargaDocumentosLoteActual | null>(null);

export function useMostrarCargaDocumentos(): AccionesCargaDocumentos {
  return useContext(AccionesCtx);
}

export function useRevisionCarga(): RevisionCargaDocumentos {
  return useContext(RevisionCtx);
}

export function CargaDocumentosTrackerProvider({ habilitado, children }: { habilitado: boolean; children: ReactNode }) {
  const seguimiento = useCargaDocumentosLoteActual({ habilitado });
  const { mostrarLote, loteEnRevision, cerrarRevision } = seguimiento;
  const acciones = useMemo<AccionesCargaDocumentos>(
    () => (habilitado ? { mostrarLote } : SIN_ACCIONES),
    [habilitado, mostrarLote],
  );
  const revision = useMemo<RevisionCargaDocumentos>(
    () => (habilitado ? { loteEnRevision, cerrarRevision } : SIN_REVISION),
    [habilitado, loteEnRevision, cerrarRevision],
  );
  return (
    <AccionesCtx.Provider value={acciones}>
      <RevisionCtx.Provider value={revision}>
        <EstadoCtx.Provider value={habilitado ? seguimiento : null}>{children}</EstadoCtx.Provider>
      </RevisionCtx.Provider>
    </AccionesCtx.Provider>
  );
}

/**
 * Tarjeta flotante arriba a la derecha del contenido (misma zona que la de la descarga masiva: no ocupa la barra
 * de marca, el dock ni el botón de Dr. FLIT). Si la de la descarga está visible, se apila debajo. Sin lote o sin
 * permiso no pinta nada. Minimizable a una pestaña de 40×56 px con icono y %, recordada por lote.
 */
export function CargaDocumentosTracker() {
  const s = useContext(EstadoCtx);
  const hayDescarga = useHayAvisoDescarga();
  const [minimizado, setMinimizado] = useCargaDocumentosMinimizado(s?.lote?.id ?? null);
  const [confirmando, setConfirmando] = useState(false);
  const pestanaRef = useRef<HTMLButtonElement>(null);
  const botonMinimizarRef = useRef<HTMLButtonElement>(null);
  const focoPendiente = useRef<'pestana' | 'tarjeta' | null>(null);

  useEffect(() => {
    const destino = focoPendiente.current;
    if (!destino) return;
    focoPendiente.current = null;
    (destino === 'pestana' ? pestanaRef : botonMinimizarRef).current?.focus();
  }, [minimizado]);

  if (!s?.lote) return null;
  const lote = s.lote;
  const tone = toneCarga(lote);
  const pct = estaProcesando(lote.estado) ? porcentajeAvance(lote) : null;
  const requiereConfirmar = ['subiendo', 'en_cola', 'analizando', 'listo_revision', 'fallido'].includes(lote.estado);

  const cambiar = (min: boolean) => {
    focoPendiente.current = min ? 'pestana' : 'tarjeta';
    setMinimizado(min);
  };

  const descartar = () => (requiereConfirmar ? setConfirmando(true) : void s.descartar());

  return (
    <div
      className={`pointer-events-none absolute inset-x-0 top-0 z-30 flex justify-end overflow-x-clip px-4 md:px-6 ${
        hayDescarga ? 'pt-[9.5rem]' : 'pt-4'
      }`}
    >
      <CargaDocumentosAlertCard
        className="pointer-events-auto w-full max-w-xs"
        lote={lote}
        errorConsulta={s.errorConsulta}
        errorAccion={s.errorAccion}
        cancelando={s.cancelando}
        trabajando={s.trabajando}
        onRevisar={s.abrirRevision}
        onDescartar={descartar}
        onReintentar={() => void s.reintentar()}
        onAnalizar={() => void s.analizarSubido()}
        onMinimizar={() => cambiar(true)}
        minimizado={minimizado}
        botonMinimizarRef={botonMinimizarRef}
      />
      {minimizado ? (
        <button
          ref={pestanaRef}
          type="button"
          data-testid="carga-docs-pestana"
          data-tone={tone}
          onClick={() => cambiar(false)}
          aria-label={`Mostrar la carga de documentos — ${textoEstadoCarga(lote)}${pct !== null ? `, ${pct} %` : ''}`}
          aria-expanded={false}
          title={TITULO_TARJETA_CARGA}
          className={`pointer-events-auto absolute right-0 flex h-14 w-10 flex-col items-center justify-center gap-0.5 rounded-l-xl border border-r-0 bg-card text-xs font-semibold tabular-nums shadow-[var(--shadow-card)] transition hover:brightness-95 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand motion-safe:animate-in motion-safe:fade-in motion-safe:slide-in-from-right motion-safe:duration-200 ${
            hayDescarga ? 'top-[9.5rem]' : 'top-4'
          }`}
          style={{
            backgroundImage: `linear-gradient(var(--badge-${tone}-bg), var(--badge-${tone}-bg))`,
            borderColor: `var(--badge-${tone}-border)`,
            color: `var(--badge-${tone}-fg)`,
          }}
        >
          <IconoCarga tone={tone} className="h-4 w-4 shrink-0" />
          {pct !== null ? <span aria-hidden="true">{pct}%</span> : null}
        </button>
      ) : null}
      {s.loteEnRevision ? (
        <RevisionCargaModal
          key={s.loteEnRevision}
          loteId={s.loteEnRevision}
          tenantId={s.tenantId}
          onVolver={s.cerrarRevision}
          onConfirmado={() => {
            // El resultado de la carga es de la HU 5.7: por ahora la tarjeta pasa a «Adjuntando documentos…».
            s.cerrarRevision();
            s.mostrarLote(lote.id, s.tenantId);
          }}
          onCancelar={async () => {
            const ok = await s.descartar();
            if (ok) s.cerrarRevision();
            return ok;
          }}
          cancelando={s.cancelando}
          errorCancelar={s.errorAccion}
        />
      ) : null}
      {confirmando ? (
        <Modal
          open
          size="sm"
          icono="alerta"
          title={TEXTO_CONFIRMAR_TITULO}
          description={TEXTO_CONFIRMAR_CUERPO}
          busy={s.cancelando}
          onClose={() => setConfirmando(false)}
          footer={
            <div className="flex flex-wrap justify-end gap-2">
              <button
                type="button"
                data-autofocus
                onClick={() => setConfirmando(false)}
                className="min-h-11 rounded-lg border border-[var(--border-strong)] px-4 py-2 text-sm font-semibold text-foreground transition hover:bg-secondary focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
              >
                Cancelar
              </button>
              <button
                type="button"
                disabled={s.cancelando}
                onClick={() => {
                  void s.descartar().finally(() => setConfirmando(false));
                }}
                className="min-h-11 rounded-lg px-4 py-2 text-sm font-semibold text-white transition hover:opacity-90 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand disabled:cursor-wait disabled:opacity-60"
                style={{ background: 'var(--badge-danger-fg)' }}
              >
                {s.cancelando ? 'Descartando…' : 'Descartar'}
              </button>
            </div>
          }
        >
          <span className="sr-only">Esta acción no se puede deshacer.</span>
        </Modal>
      ) : null}
    </div>
  );
}
