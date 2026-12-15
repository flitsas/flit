'use client';

import { Icono } from '@flit/ui/Icono';
import { InlineAlert } from '@/components/atom/InlineAlert';
import { documentLabel } from '@/lib/tramites/document-labels';
import { separarObligatorios } from '@/lib/tramites/carga-documentos/resultado';
import type { ItemFaltantes } from '@/lib/tramites/carga-documentos/tipos';
import { ChipsFaltantes } from './ChipsFaltantes';

/**
 * Épica #14676 · HU 5.2 — columna «Qué falta» de una fila: chips «Falta» (obligatorios) y «Opcional» (aparte, no
 * suman a «Falta»), la línea «Ya tiene» con check (candado solo en lo cargado por FLITO) y los avisos de prenda.
 * Es solo lectura: informa, no bloquea.
 */
export const TEXTO_SIN_PENDIENTES = 'Completo · sin pendientes';
/** Sin obligatorios por cubrir pero con opcionales: es «Completo» igual que en el resultado; los opcionales van en su chip. */
export const TEXTO_COMPLETO_SOLO_OPCIONALES = 'Completo · solo quedan opcionales';
export const TEXTO_PRENDA_SIN_DECISION = 'Falta la decisión de prenda. Complétala en el trámite.';
export const TEXTO_ACREEDOR_PENDIENTE = 'Acreedor de la prenda: se completa en el trámite.';
export const TEXTO_FLITO_NO_SE_REEMPLAZA = 'Cargado por FLITO: no se reemplaza';

const MAX_FALTA = 3;
const MAX_OPCIONAL = 2;

/** Reparto de los faltantes de un trámite; lo usa la columna y la fila para saber si está completo. */
export function analizarFaltantes(faltantes: ItemFaltantes['faltantes']) {
  const { obligatorios, opcionales } = separarObligatorios(faltantes.filter((f) => f.cargableEnLote));
  const prendaSinDecision = faltantes.some((f) => !f.cargableEnLote && f.origen === 'gravamen');
  const otrosBloqueados = faltantes.filter((f) => !f.cargableEnLote && f.origen !== 'gravamen');
  const hayPrenda = faltantes.some((f) => f.origen === 'prenda');
  const sinNada =
    obligatorios.length === 0 && opcionales.length === 0 && !prendaSinDecision && otrosBloqueados.length === 0;
  const soloOpcionales =
    obligatorios.length === 0 && opcionales.length > 0 && !prendaSinDecision && otrosBloqueados.length === 0;
  return {
    obligatorios,
    opcionales,
    prendaSinDecision,
    otrosBloqueados,
    hayPrenda,
    sinNada,
    soloOpcionales,
  };
}

/** Un trámite está completo si no tiene nada pendiente ni avisos de prenda. */
export const esTramiteCompleto = (faltantes: ItemFaltantes['faltantes']): boolean =>
  analizarFaltantes(faltantes).sinNada;

export interface FaltantesTramiteProps {
  faltantes: ItemFaltantes['faltantes'];
  yaCargados: ItemFaltantes['yaCargados'];
  /** Enlace al trámite para completar lo que se resuelve allá (decisión de prenda). */
  hrefTramite: string | null;
}

function YaTiene({ yaCargados }: { yaCargados: ItemFaltantes['yaCargados'] }) {
  const vistos = new Map<string, boolean>();
  for (const d of yaCargados) {
    const nombre = documentLabel(d.docTipo);
    vistos.set(nombre, (vistos.get(nombre) ?? false) || !!d.esFlito);
  }
  if (vistos.size === 0) return null;
  return (
    <p className="m-0 flex flex-wrap items-center gap-x-1 text-xs text-[color:var(--di-text-tertiary)]">
      <Icono nombre="check" className="h-3.5 w-3.5 shrink-0 text-[color:var(--badge-success-fg)]" />
      <span className="font-semibold">Ya tiene:</span>
      {[...vistos].map(([nombre, flito], i) => (
        <span key={nombre} className="inline-flex items-center gap-1">
                    {flito ? (
            <span title={TEXTO_FLITO_NO_SE_REEMPLAZA} className="inline-flex items-center gap-1">
              <span data-testid="ya-tiene-flito" className="inline-flex">
                <Icono nombre="candado" className="h-3 w-3 shrink-0" etiqueta={TEXTO_FLITO_NO_SE_REEMPLAZA} />
              </span>
              {nombre}
            </span>
          ) : (
            nombre
          )}
          {i < vistos.size - 1 ? <span aria-hidden="true">·</span> : null}
        </span>
      ))}
    </p>
  );
}

export function FaltantesTramite({ faltantes, yaCargados, hrefTramite }: FaltantesTramiteProps) {
  const { obligatorios, opcionales, prendaSinDecision, otrosBloqueados, hayPrenda, sinNada, soloOpcionales } =
    analizarFaltantes(faltantes);

  return (
    <div className="flex flex-col gap-1.5">
      {sinNada || soloOpcionales ? (
        <p className="m-0 inline-flex items-center gap-1 text-xs font-semibold text-[color:var(--di-text-secondary)]">
          <Icono nombre="check" className="h-3.5 w-3.5 shrink-0 text-[color:var(--badge-success-fg)]" />
          {sinNada ? TEXTO_SIN_PENDIENTES : TEXTO_COMPLETO_SOLO_OPCIONALES}
        </p>
      ) : null}

      {obligatorios.length > 0 ? (
        <ChipsFaltantes tono="falta" etiquetas={obligatorios.map((f) => f.label)} maximo={MAX_FALTA} />
      ) : null}

      {opcionales.length > 0 ? (
        <ChipsFaltantes tono="opcional" etiquetas={opcionales.map((f) => f.label)} maximo={MAX_OPCIONAL} />
      ) : null}

      <YaTiene yaCargados={yaCargados} />

      {prendaSinDecision ? (
        <InlineAlert tone="warning" compact>
          <span>{TEXTO_PRENDA_SIN_DECISION} </span>
          {hrefTramite ? (
            <a
              href={hrefTramite}
              target="_blank"
              rel="noopener noreferrer"
              className="inline-flex items-center gap-1 font-semibold underline underline-offset-2 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand max-lg:min-h-11"
            >
              Abrir trámite
              <Icono nombre="ojo" className="h-3.5 w-3.5" />
            </a>
          ) : null}
        </InlineAlert>
      ) : null}

      {hayPrenda ? <p className="m-0 text-xs text-muted-foreground">{TEXTO_ACREEDOR_PENDIENTE}</p> : null}

      {otrosBloqueados.map((f) => (
        <p key={f.docTipo} className="m-0 text-xs text-muted-foreground">
          {f.label}: {f.motivoNoCargable ?? 'se completa en el trámite.'}
        </p>
      ))}
    </div>
  );
}
