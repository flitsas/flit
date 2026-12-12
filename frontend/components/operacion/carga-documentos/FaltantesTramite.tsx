'use client';

import { useState } from 'react';
import { InlineAlert } from '@/components/atom/InlineAlert';
import { documentLabel } from '@/lib/tramites/document-labels';
import type { ItemFaltantes } from '@/lib/tramites/carga-documentos/tipos';

/**
 * Épica #14676 · HU 5.2 — columna «Faltan» de una fila: lo que le falta al trámite, lo que ya tiene, y los
 * avisos de prenda. Es solo lectura: informa, no bloquea.
 */
export const TEXTO_SIN_PENDIENTES = 'Este trámite no tiene documentos pendientes.';
export const TEXTO_PRENDA_SIN_DECISION =
  'Falta la decisión de prenda: complétala en el trámite para cargar su documento';
export const TEXTO_ACREEDOR_PENDIENTE = 'Acreedor de la prenda: se completa en el trámite.';
export const TEXTO_FLITO_NO_SE_REEMPLAZA = 'Lo cargado por FLITO no se reemplaza.';

const VISIBLES = 4;

export interface FaltantesTramiteProps {
  faltantes: ItemFaltantes['faltantes'];
  yaCargados: ItemFaltantes['yaCargados'];
  /** Enlace al trámite para completar lo que se resuelve allá (decisión de prenda). */
  hrefTramite: string | null;
}

export function FaltantesTramite({ faltantes, yaCargados, hrefTramite }: FaltantesTramiteProps) {
  const [abierta, setAbierta] = useState(false);
  const cargables = faltantes.filter((f) => f.cargableEnLote);
  const prendaSinDecision = faltantes.some((f) => !f.cargableEnLote && f.origen === 'gravamen');
  const otrosBloqueados = faltantes.filter((f) => !f.cargableEnLote && f.origen !== 'gravamen');
  const hayPrenda = faltantes.some((f) => f.origen === 'prenda');

  const tiene = [...new Set(yaCargados.map((d) => documentLabel(d.docTipo)))];
  const hayFlito = yaCargados.some((d) => d.esFlito);

  const sinNada = cargables.length === 0 && !prendaSinDecision && otrosBloqueados.length === 0;
  const visibles = abierta ? cargables : cargables.slice(0, VISIBLES);
  const resto = cargables.length - VISIBLES;

  return (
    <div className="flex flex-col gap-1">
      {sinNada ? <p className="text-muted-foreground">{TEXTO_SIN_PENDIENTES}</p> : null}

      {cargables.length > 0 ? (
        <p className="text-foreground">
          <span className="font-semibold">Faltan: </span>
          {visibles.map((f) => f.label).join(', ')}
          {resto > 0 ? (
            <>
              {' '}
              <button
                type="button"
                aria-expanded={abierta}
                onClick={() => setAbierta((v) => !v)}
                className="font-semibold text-flit-brand-ink underline-offset-2 hover:underline focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand max-lg:min-h-11!"
              >
                {abierta ? 'ver menos' : `y ${resto} más`}
              </button>
            </>
          ) : null}
        </p>
      ) : null}

      {tiene.length > 0 ? (
        <p className="text-muted-foreground">
          <span className="font-semibold">Ya tiene: </span>
          {tiene.join(', ')}
          {hayFlito ? <> · {TEXTO_FLITO_NO_SE_REEMPLAZA}</> : null}
        </p>
      ) : null}

      {prendaSinDecision ? (
        <InlineAlert tone="warning" compact>
          <span>{TEXTO_PRENDA_SIN_DECISION}. </span>
          {hrefTramite ? (
            <a
              href={hrefTramite}
              target="_blank"
              rel="noopener noreferrer"
              className="font-semibold underline underline-offset-2 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
            >
              Abrir trámite
            </a>
          ) : null}
        </InlineAlert>
      ) : null}

      {hayPrenda ? <p className="text-muted-foreground">{TEXTO_ACREEDOR_PENDIENTE}</p> : null}

      {otrosBloqueados.map((f) => (
        <p key={f.docTipo} className="text-muted-foreground">
          {f.label}: {f.motivoNoCargable ?? 'se completa en el trámite.'}
        </p>
      ))}
    </div>
  );
}
