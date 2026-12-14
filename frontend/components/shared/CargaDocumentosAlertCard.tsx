'use client';

import { useId, type ComponentType, type Ref } from 'react';
import { ChevronsRight } from 'lucide-react';
import { Cargador } from '@flit/ui/Loader';
import { Icono as IconoKit } from '@flit/ui/Icono';
import { BarraProgreso } from '@flit/ui/BarraProgreso';
import { iconoComo, type IconoComoProps } from '@flit/ui/iconoComo';
import type { StatusTone } from '@/components/atom/StatusBadge';
import {
  anuncioAnalizandoDe,
  anuncioInicioDe,
  palabraDocumentos,
  textoAdjuntandoDe,
  textoAnalizandoDe,
  textoAvanceDe,
  textoResumenLoteDe,
  textoSubiendoSinAnalizarDe,
  ANUNCIO_FALLO,
  ANUNCIO_LISTA,
  estaProcesando,
  porcentajeAvance,
  TEXTO_CADUCADA,
  TEXTO_FALLO_GENERAL,
  TEXTO_LISTA,
  TEXTO_PUEDES_CERRAR,
  TEXTO_SIN_CONEXION,
  TEXTO_TERMINADA,
  TEXTO_TERMINADA_PARCIAL,
  tituloBaseTarjeta,
  tituloTarjeta,
  type LoteCarga,
} from '@/lib/tramites/carga-documentos/lote';

/**
 * Épica #14676 · HU 5.4 — tarjeta flotante de la carga de documentos. Hermana de `LoteDescargaAlertCard`
 * (mismo aspecto: radio 12 px, borde y tinte del tono `--badge-{tone}-*`, sombra `--shadow-card`, minimizable),
 * pero NUEVA: no modifica la de la descarga masiva.
 *
 * Estados: procesando (Cargador pequeño + «Analizando {x} de {y} documentos» + barra), lista («Lista para revisar»
 * + «Revisar»), subiendo sin analizar, adjuntando, terminada, fallo (+ «Reintentar»), caducada y sin conexión.
 * Siempre con «Descartar» cuando hay algo que descartar.
 *
 * Accesibilidad: la región viva `role="status"` `aria-live="polite"` `aria-atomic` está montada desde el primer
 * render y dice solo los anuncios del diseño: cada 10 % o al cambiar de estado (el texto se deriva del tramo del
 * 10 %, así que no cambia en cada consulta). El foco NO se mueve cuando termina el análisis. Con «menos movimiento»
 * el `Cargador` queda quieto (CSS de `@flit/ui`) y la barra no anima; el texto sigue informando.
 */

const ICONO: Record<StatusTone, ComponentType<IconoComoProps>> = {
  info: iconoComo('reloj'),
  warning: iconoComo('alerta'),
  success: iconoComo('check'),
  danger: iconoComo('alerta'),
  neutral: iconoComo('archivo'),
};

export function IconoCarga({ tone, className }: { tone: StatusTone; className?: string }) {
  const Icono = ICONO[tone];
  return <Icono className={className} aria-hidden="true" />;
}

export function toneCarga(l: LoteCarga): StatusTone {
  switch (l.estado) {
    case 'listo_revision':
    case 'completado':
      return 'success';
    case 'completado_parcial':
    case 'subiendo':
      return 'warning';
    case 'fallido':
      return 'danger';
    case 'expirado':
    case 'cancelado':
      return 'neutral';
    default:
      return 'info';
  }
}

/** Frase corta del estado (nombre accesible de la pestaña minimizada). */
export function textoEstadoCarga(l: LoteCarga): string {
  switch (l.estado) {
    case 'listo_revision':
      return TEXTO_LISTA;
    case 'subiendo':
      return textoSubiendoSinAnalizarDe(l.tipo);
    case 'confirmando':
      return textoAdjuntandoDe(l.tipo);
    case 'completado':
      return TEXTO_TERMINADA;
    case 'completado_parcial':
      return TEXTO_TERMINADA_PARCIAL;
    case 'fallido':
      return TEXTO_FALLO_GENERAL;
    case 'expirado':
    case 'cancelado':
      return TEXTO_CADUCADA;
    default:
      return textoAnalizandoDe(l.tipo);
  }
}

/** Lo que dice la región viva: derivado, para que solo cambie cada 10 % o al cambiar de estado. */
export function anuncioCarga(l: LoteCarga): string {
  if (l.estado === 'listo_revision') return ANUNCIO_LISTA;
  if (l.estado === 'fallido') return ANUNCIO_FALLO;
  if (l.estado === 'expirado') return TEXTO_CADUCADA;
  if (l.estado === 'completado') return TEXTO_TERMINADA;
  if (l.estado === 'completado_parcial') return TEXTO_TERMINADA_PARCIAL;
  if (l.estado === 'confirmando') return textoAdjuntandoDe(l.tipo);
  if (l.estado === 'subiendo') return textoSubiendoSinAnalizarDe(l.tipo);
  const tramo = Math.floor((porcentajeAvance(l) ?? 0) / 10) * 10;
  return tramo <= 0 ? anuncioInicioDe(l.tipo) : anuncioAnalizandoDe(tramo, l.tipo);
}

const BOTON_BASE =
  'inline-flex min-h-11! items-center justify-center gap-1 rounded-full px-3 py-1 text-xs font-semibold transition focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand disabled:cursor-wait disabled:opacity-60';

export interface CargaDocumentosAlertCardProps {
  lote: LoteCarga;
  errorConsulta?: boolean;
  /** Error de una acción (cancelar, reintentar, analizar). */
  errorAccion?: string | null;
  cancelando?: boolean;
  trabajando?: boolean;
  onRevisar?: () => void;
  /** HU 5.7: abre «Carga terminada» (solo con el lote `completado` o `completado_parcial`). */
  onVerResultado?: () => void;
  onDescartar?: () => void;
  onReintentar?: () => void;
  onAnalizar?: () => void;
  onMinimizar?: () => void;
  minimizado?: boolean;
  botonMinimizarRef?: Ref<HTMLButtonElement>;
  className?: string;
}

export function CargaDocumentosAlertCard({
  lote,
  errorConsulta = false,
  errorAccion = null,
  cancelando = false,
  trabajando = false,
  onRevisar,
  onVerResultado,
  onDescartar,
  onReintentar,
  onAnalizar,
  onMinimizar,
  minimizado = false,
  botonMinimizarRef,
  className,
}: CargaDocumentosAlertCardProps) {
  const cardId = useId();
  const tone = toneCarga(lote);
  const Icono = ICONO[tone];
  const procesando = estaProcesando(lote.estado) || lote.estado === 'confirmando';
  const pct = porcentajeAvance(lote);
  const { archivosProcesados: hechos, archivosTotal: total } = lote.avance;
  const oculto = minimizado ? { inert: true, 'aria-hidden': true as const } : {};
  const puedeDescartar = lote.estado !== 'confirmando';
  const titulo = tituloTarjeta(lote.totalTramites, lote.tipo);

  return (
    <section
      id={cardId}
      aria-label={tituloBaseTarjeta(lote.tipo)}
      title={tituloBaseTarjeta(lote.tipo)}
      data-testid="carga-docs-card"
      data-tone={tone}
      data-minimizado={minimizado ? 'true' : 'false'}
      className={`rounded-xl border bg-card px-3 py-2 text-xs shadow-[var(--shadow-card)] motion-safe:transition-[transform,opacity] motion-safe:duration-200 motion-safe:ease-out motion-reduce:transition-none ${
        minimizado ? 'pointer-events-none translate-x-[calc(100%+1.5rem)] opacity-0' : 'translate-x-0 opacity-100'
      } ${className ?? ''}`}
      style={{
        backgroundImage: `linear-gradient(var(--badge-${tone}-bg), var(--badge-${tone}-bg))`,
        borderColor: `var(--badge-${tone}-border)`,
      }}
    >
      {/* Región viva montada desde el primer render; solo cambia con los anuncios del diseño. */}
      <p role="status" aria-live="polite" aria-atomic="true" className="sr-only" data-testid="carga-docs-anuncio">
        {anuncioCarga(lote)}
      </p>
      <div className="flex items-center gap-2" {...oculto}>
        {procesando ? (
          <span className="flit-cargador inline-flex shrink-0" data-testid="carga-docs-cargador">
            <Cargador className="!h-7 !w-7" />
          </span>
        ) : (
          <Icono className="h-4 w-4 shrink-0" style={{ color: `var(--badge-${tone}-fg)` }} aria-hidden="true" />
        )}
        <h2 className="min-w-0 flex-1 font-semibold leading-tight" style={{ color: `var(--badge-${tone}-fg)` }}>
          {titulo}
        </h2>
        {procesando && pct !== null ? (
          <span className="shrink-0 font-semibold tabular-nums" style={{ color: `var(--badge-${tone}-fg)` }}>
            {pct}%
          </span>
        ) : null}
        {onMinimizar ? (
          <button
            ref={botonMinimizarRef}
            type="button"
            onClick={onMinimizar}
            aria-label={`Minimizar la carga de ${palabraDocumentos(lote.tipo)}`}
            aria-expanded={!minimizado}
            aria-controls={cardId}
            className="-my-1 -mr-1 inline-flex h-11 w-11 shrink-0 items-center justify-center rounded-full text-flit-primary/70 transition hover:bg-flit-brand/10 hover:text-flit-brand focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand dark:text-white/70"
          >
            <ChevronsRight className="h-4 w-4" aria-hidden="true" />
          </button>
        ) : null}
      </div>

      <div {...oculto}>
        <p className="mt-1 font-semibold text-flit-primary dark:text-white">
          {estaProcesando(lote.estado) ? `Analizando ${textoAvanceDe(hechos, total, lote.tipo)}` : textoEstadoCarga(lote)}
        </p>

        {lote.estado === "listo_revision" && lote.avance.archivosTotal > 0 ? (
          <p
            className="mt-0.5 text-xs text-flit-primary/80 dark:text-white/80"
            data-testid="carga-docs-resumen"
          >
            {textoResumenLoteDe(
              lote.avance.archivosTotal,
              lote.avance.tramitesTotal || lote.totalTramites,
              lote.tipo,
            )}
          </p>
        ) : null}

        {procesando ? (
          <BarraProgreso
            className="mt-1.5 !h-1.5"
            etiqueta={`Avance del análisis de ${palabraDocumentos(lote.tipo)}`}
            valor={hechos}
            maximo={total}
            textoValor={textoAvanceDe(hechos, total, lote.tipo)}
          />
        ) : null}
        {estaProcesando(lote.estado) ? (
          <p className="mt-1 text-flit-primary/80 dark:text-white/80">{TEXTO_PUEDES_CERRAR}</p>
        ) : null}

        {errorConsulta && procesando ? (
          <p className="mt-1.5 text-flit-primary/70 dark:text-white/70">{TEXTO_SIN_CONEXION}</p>
        ) : null}
        {lote.estado === 'expirado' ? (
          <p className="mt-1 text-flit-primary/80 dark:text-white/80">{TEXTO_CADUCADA}</p>
        ) : null}
        {errorAccion ? (
          <p role="alert" className="mt-1.5 font-semibold" style={{ color: 'var(--badge-danger-fg)' }}>
            {errorAccion}
          </p>
        ) : null}

        <div className="mt-1.5 flex flex-wrap items-center justify-end gap-1">
          {lote.estado === 'listo_revision' && onRevisar ? (
            <button
              type="button"
              onClick={onRevisar}
              className={`${BOTON_BASE} bg-flit-brand text-white hover:opacity-90`}
            >
              Revisar
            </button>
          ) : null}
          {(lote.estado === 'completado' || lote.estado === 'completado_parcial') &&
          onVerResultado ? (
            <button
              type="button"
              onClick={onVerResultado}
              className={`${BOTON_BASE} bg-flit-brand text-white hover:opacity-90`}
            >
              Ver resultado
            </button>
          ) : null}
          {lote.estado === 'subiendo' && onAnalizar ? (
            <button
              type="button"
              onClick={onAnalizar}
              disabled={trabajando}
              aria-busy={trabajando}
              className={`${BOTON_BASE} bg-flit-brand text-white hover:opacity-90`}
            >
              {`Analizar ${palabraDocumentos(lote.tipo)}`}
            </button>
          ) : null}
          {lote.estado === 'fallido' && onReintentar ? (
            <button
              type="button"
              onClick={onReintentar}
              disabled={trabajando}
              aria-busy={trabajando}
              className={`${BOTON_BASE} border border-[var(--border-strong)] text-foreground hover:bg-secondary`}
            >
              Reintentar
            </button>
          ) : null}
          {errorConsulta && procesando && onReintentar ? (
            <button
              type="button"
              onClick={onReintentar}
              disabled={trabajando}
              className={`${BOTON_BASE} border border-[var(--border-strong)] text-foreground hover:bg-secondary`}
            >
              Reintentar
            </button>
          ) : null}
          {puedeDescartar && onDescartar ? (
            <button
              type="button"
              onClick={onDescartar}
              disabled={cancelando}
              aria-busy={cancelando}
              className={`${BOTON_BASE} hover:bg-[var(--badge-danger-bg)]`}
              style={{ color: 'var(--badge-danger-fg)' }}
            >
              <IconoKit nombre="cerrar" className="h-3.5 w-3.5" />
              {lote.estado === 'completado' ||
              lote.estado === 'completado_parcial' ||
              lote.estado === 'expirado'
                ? 'Cerrar'
                : cancelando
                  ? 'Descartando…'
                  : 'Descartar'}
            </button>
          ) : null}
        </div>
      </div>
    </section>
  );
}
