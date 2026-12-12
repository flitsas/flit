'use client';

import { useState } from 'react';
import { Icono } from '@flit/ui/Icono';

/**
 * Épica #14676 — fila de chips de «Falta» (tono aviso) u «Opcional» (neutro, borde punteado) con el botón «+N»
 * que despliega el resto. Colores solo de los pares `--badge-*` (AA); el significado nunca va solo en el color.
 */
export type TonoChipFaltante = 'falta' | 'opcional';

const TONOS: Record<TonoChipFaltante, { estilo: React.CSSProperties; borde: string; prefijo: string }> = {
  falta: {
    estilo: {
      background: 'var(--badge-warning-bg)',
      color: 'var(--badge-warning-fg)',
      borderColor: 'var(--badge-warning-border)',
    },
    borde: 'border-solid',
    prefijo: 'Falta',
  },
  opcional: {
    estilo: {
      background: 'var(--badge-neutral-bg)',
      color: 'var(--badge-neutral-fg)',
      borderColor: 'var(--badge-neutral-border)',
    },
    borde: 'border-dashed',
    prefijo: 'Opcional',
  },
};

const FOCO = 'focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-1';

export function ChipsFaltantes({
  tono,
  etiquetas,
  maximo,
}: {
  tono: TonoChipFaltante;
  etiquetas: readonly string[];
  maximo: number;
}) {
  const [abierta, setAbierta] = useState(false);
  const { estilo, borde, prefijo } = TONOS[tono];
  const visibles = abierta ? etiquetas : etiquetas.slice(0, maximo);
  const resto = etiquetas.length - maximo;
  const chip = `inline-flex max-w-full items-center gap-1 rounded-md border px-2 py-0.5 text-xs font-semibold [overflow-wrap:anywhere] ${borde}`;

  return (
    <ul className="m-0 flex list-none flex-wrap items-center gap-1 p-0" data-testid={`chips-${tono}`}>
      {visibles.map((e, i) => (
        <li key={e} className={chip} style={estilo}>
          {i === 0 && tono === 'falta' ? <Icono nombre="alerta" className="h-3 w-3 shrink-0" /> : null}
          {i === 0 ? `${prefijo} · ${e}` : e}
        </li>
      ))}
      {resto > 0 ? (
        <li>
          <button
            type="button"
            aria-expanded={abierta}
            onClick={() => setAbierta((v) => !v)}
            className={`${chip} border-dashed hover:bg-secondary ${FOCO} max-lg:min-h-11!`}
            style={estilo}
          >
            {abierta ? 'Ver menos' : `+${resto}`}
          </button>
        </li>
      ) : null}
    </ul>
  );
}
