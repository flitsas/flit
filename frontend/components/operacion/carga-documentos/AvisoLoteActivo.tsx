'use client';

import { InlineAlert } from '@/components/atom/InlineAlert';
import { TEXTO_LOTE_ACTIVO_EN_CURSO } from '@/lib/tramites/carga-documentos/lote';

/**
 * Épica #14676 · HU 5.4 — 409 `lote_activo`: ya existe una carga de la persona. Ofrece «Retomar» (abre la tarjeta
 * de ese lote) o «Cancelar y empezar de nuevo» (cancela el lote activo y deja volver a intentar).
 */
export interface AvisoLoteActivoProps {
  /** Cancelando el lote activo. */
  ocupado: boolean;
  /** Error al cancelar (p. ej. el lote ya se está adjuntando). */
  error: string | null;
  onRetomar: () => void;
  onCancelarYEmpezar: () => void;
}

const BOTON =
  'inline-flex min-h-11! items-center justify-center rounded-lg px-4 py-2 text-sm font-semibold transition focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand disabled:cursor-wait disabled:opacity-60';

export function AvisoLoteActivo({ ocupado, error, onRetomar, onCancelarYEmpezar }: AvisoLoteActivoProps) {
  return (
    <div className="flex flex-col gap-3" data-testid="aviso-lote-activo">
      <InlineAlert tone="warning" title="Ya tienes una carga en curso">
        {TEXTO_LOTE_ACTIVO_EN_CURSO}
      </InlineAlert>
      <div className="flex flex-wrap gap-2">
        <button type="button" onClick={onRetomar} disabled={ocupado} className={`${BOTON} bg-flit-brand text-white hover:opacity-90`}>
          Retomar
        </button>
        <button
          type="button"
          onClick={onCancelarYEmpezar}
          disabled={ocupado}
          aria-busy={ocupado}
          className={`${BOTON} border border-[var(--border-strong)] text-foreground hover:bg-secondary`}
        >
          {ocupado ? 'Cancelando…' : 'Cancelar y empezar de nuevo'}
        </button>
      </div>
      {error ? (
        <InlineAlert tone="error" compact>
          {error}
        </InlineAlert>
      ) : null}
    </div>
  );
}
