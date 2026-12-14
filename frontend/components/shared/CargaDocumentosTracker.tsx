'use client';

import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { Modal } from '@/components/atom/Modal';
import { useCargaDocumentosLoteActual, type UseCargaDocumentosLoteActual } from '@/hooks/useCargaDocumentosLoteActual';
import { useCargaDocumentosMinimizado } from '@/hooks/useCargaDocumentosMinimizado';
import { useHayAvisoDescarga } from './LoteDescargaTracker';
import { RevisionCargaModal } from './RevisionCargaModal';
import { ResultadoCargaModal } from './ResultadoCargaModal';
import { CargaDocumentosAlertCard, IconoCarga, textoEstadoCarga, toneCarga } from './CargaDocumentosAlertCard';
import {
  estaProcesando,
  porcentajeAvance,
  TEXTO_CONFIRMAR_CUERPO,
  TEXTO_CONFIRMAR_TITULO,
  tituloBaseTarjeta,
  type TipoLote,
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
  mostrarLote: (loteId: string, tenantId?: string, tipo?: TipoLote) => void;
}

export interface RevisionCargaDocumentos {
  /** Lote cuya revisión se pidió abrir con «Revisar»; null si ninguno. */
  loteEnRevision: string | null;
  cerrarRevision: () => void;
}

const SIN_ACCIONES: AccionesCargaDocumentos = { mostrarLote: () => undefined };
const SIN_REVISION: RevisionCargaDocumentos = { loteEnRevision: null, cerrarRevision: () => undefined };

/**
 * HU 5.7 — avisos del resultado al listado: «Nueva carga» (reabre la ventana de carga con los mismos marcados) y
 * «Volver al listado» (limpia la selección y refresca). Son contadores: quien escucha reacciona cuando cambian.
 */
export interface SenalesCargaDocumentos {
  nuevaCarga: number;
  volverAlListado: number;
}
interface EmisorSenales {
  pedirNuevaCarga: () => void;
  pedirVolverAlListado: () => void;
}
const SIN_SENALES: SenalesCargaDocumentos = { nuevaCarga: 0, volverAlListado: 0 };
const SIN_EMISOR: EmisorSenales = { pedirNuevaCarga: () => undefined, pedirVolverAlListado: () => undefined };
const SenalesCtx = createContext<SenalesCargaDocumentos>(SIN_SENALES);
const EmisorCtx = createContext<EmisorSenales>(SIN_EMISOR);

/** Para el listado y el botón «Cargar documentos»: cambian cuando la persona elige una acción del resultado. */
export function useSenalesCargaDocumentos(): SenalesCargaDocumentos {
  return useContext(SenalesCtx);
}

const AccionesCtx = createContext<AccionesCargaDocumentos>(SIN_ACCIONES);
const RevisionCtx = createContext<RevisionCargaDocumentos>(SIN_REVISION);
const EstadoCtx = createContext<UseCargaDocumentosLoteActual | null>(null);

export function useMostrarCargaDocumentos(): AccionesCargaDocumentos {
  return useContext(AccionesCtx);
}

export function useRevisionCarga(): RevisionCargaDocumentos {
  return useContext(RevisionCtx);
}

export function CargaDocumentosTrackerProvider({
  habilitado,
  recuperarLicencias = false,
  children,
}: {
  habilitado: boolean;
  /** OT: al recargar recupera también el lote de licencias en curso. */
  recuperarLicencias?: boolean;
  children: ReactNode;
}) {
  const seguimiento = useCargaDocumentosLoteActual({ habilitado, recuperarLicencias });
  const { mostrarLote, loteEnRevision, cerrarRevision } = seguimiento;
  const acciones = useMemo<AccionesCargaDocumentos>(
    () => (habilitado ? { mostrarLote } : SIN_ACCIONES),
    [habilitado, mostrarLote],
  );
  const revision = useMemo<RevisionCargaDocumentos>(
    () => (habilitado ? { loteEnRevision, cerrarRevision } : SIN_REVISION),
    [habilitado, loteEnRevision, cerrarRevision],
  );
  const [senales, setSenales] = useState<SenalesCargaDocumentos>(SIN_SENALES);
  const emisor = useMemo<EmisorSenales>(
    () => ({
      pedirNuevaCarga: () => setSenales((p) => ({ ...p, nuevaCarga: p.nuevaCarga + 1 })),
      pedirVolverAlListado: () => setSenales((p) => ({ ...p, volverAlListado: p.volverAlListado + 1 })),
    }),
    [],
  );
  return (
    <AccionesCtx.Provider value={acciones}>
      <RevisionCtx.Provider value={revision}>
        <SenalesCtx.Provider value={senales}>
          <EmisorCtx.Provider value={emisor}>
            <EstadoCtx.Provider value={habilitado ? seguimiento : null}>{children}</EstadoCtx.Provider>
          </EmisorCtx.Provider>
        </SenalesCtx.Provider>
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
  // Lote cuyo resultado se pidió ver; solo aplica mientras ese lote siga en la tarjeta.
  const [verResultadoDe, setVerResultadoDe] = useState<string | null>(null);
  const { pedirNuevaCarga, pedirVolverAlListado } = useContext(EmisorCtx);
  const pestanaRef = useRef<HTMLButtonElement>(null);
  const botonMinimizarRef = useRef<HTMLButtonElement>(null);
  const focoPendiente = useRef<'pestana' | 'tarjeta' | null>(null);

  useEffect(() => {
    const destino = focoPendiente.current;
    if (!destino) return;
    focoPendiente.current = null;
    (destino === 'pestana' ? pestanaRef : botonMinimizarRef).current?.focus();
  }, [minimizado]);

  const cerrarResultado = useCallback(() => setVerResultadoDe(null), []);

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
        onVerResultado={() => setVerResultadoDe(lote.id)}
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
          aria-label={`Mostrar la ${lote.tipo === 'licencias_ot' ? 'carga de licencias' : 'carga de documentos'} — ${textoEstadoCarga(lote)}${pct !== null ? `, ${pct} %` : ''}`}
          aria-expanded={false}
          title={tituloBaseTarjeta(lote.tipo)}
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
          tipo={lote.tipo}
          onVolver={s.cerrarRevision}
          onConfirmado={() => {
            // HU 5.7: la misma ventana pasa al avance y, al terminar, al resultado («Carga terminada»).
            s.cerrarRevision();
            s.mostrarLote(lote.id, s.tenantId, lote.tipo);
            setVerResultadoDe(lote.id);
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
      {verResultadoDe === lote.id && !s.loteEnRevision ? (
        <ResultadoCargaModal
          lote={lote}
          tenantId={s.tenantId}
          onCerrar={cerrarResultado}
          onNuevaCarga={() => {
            setVerResultadoDe(null);
            void s.descartar();
            pedirNuevaCarga();
          }}
          onVolverAlListado={() => {
            setVerResultadoDe(null);
            void s.descartar();
            pedirVolverAlListado();
          }}
          onReintentado={() => s.mostrarLote(lote.id, s.tenantId, lote.tipo)}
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
                className="min-h-11! rounded-lg border border-[var(--border-strong)] px-4 py-2 text-sm font-semibold text-foreground transition hover:bg-secondary focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
              >
                Cancelar
              </button>
              <button
                type="button"
                disabled={s.cancelando}
                onClick={() => {
                  void s.descartar().finally(() => setConfirmando(false));
                }}
                className="min-h-11! rounded-lg px-4 py-2 text-sm font-semibold text-white transition hover:opacity-90 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand disabled:cursor-wait disabled:opacity-60"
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
