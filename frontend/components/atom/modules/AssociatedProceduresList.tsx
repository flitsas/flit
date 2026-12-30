'use client';

import { useEffect, useState } from 'react';
import { Icono } from "@flit/ui/Icono";
import type { LinkedProcedureRef } from '@/lib/api/types/procedure-runtime';
import { familiaLabel } from '@/lib/api/types/familia-labels';
import { estadoChipStyle, estadoLabel } from '@/lib/tramites/estados';
import { decodeJwtPayload, isSuperAdmin } from '@/lib/auth/jwt';
import { getToken } from '@/lib/api/client';
import { hrefTramite } from '@/lib/tramites/href-tramite';

export type AssociatedProcedureItem = {
  instanceId: string;
  referenceNumber: string;
  status?: string;
  modalidad?: string | null;
  /** True si es el trámite primario de la fila/detalle. */
  primary?: boolean;
};

/** AB#15144 — cuántos se ven sin desplegar y desde cuántos aparece el buscador por número. */
export const TRAMITES_A_LA_VISTA = 3;
export const TRAMITES_PARA_BUSCADOR = 15;

/** Primero lo que todavía se puede corregir; los cerrados al final. Sin estado conocido, en la mitad. */
const ORDEN_ESTADO: Record<string, number> = {
  borrador: 0,
  subsanacion: 1,
  rechazado: 2,
  preparado: 3,
  preasignacion: 4,
  asignado: 5,
  entregado: 6,
  aprobado: 8,
  revocado: 9,
  anulado: 10,
};
const ORDEN_SIN_ESTADO = 7;

/** El trámite del registro que se está viendo va primero; el resto por estado, sin alterar el orden entre iguales. */
export function ordenarTramites(
  procedures: AssociatedProcedureItem[],
  actualId?: string | null,
): AssociatedProcedureItem[] {
  const peso = (p: AssociatedProcedureItem) =>
    actualId && p.instanceId === actualId ? -1 : (ORDEN_ESTADO[p.status ?? ''] ?? ORDEN_SIN_ESTADO);
  return [...procedures].sort((a, b) => peso(a) - peso(b));
}

/**
 * HU #11069 — lista de trámites asociados a una VID (primario + vinculados).
 * En detalle usa el mismo patrón de disclosure que el tracking («Ver trámites»).
 */
export function AssociatedProceduresList({
  procedures,
  ariaLabel = 'Trámites asociados a esta validación',
  compact = false,
  /** Detalle: colapsable como IdentityValidationTrackingPanel. */
  collapsible = false,
  defaultOpen = false,
  /**
   * HU #12709 — `false` en modo consulta de la red: el trámite de una compañía hija no se abre desde la
   * vista propia de la cabeza, así que se muestra sin enlace.
   */
  linkable = true,
  /**
   * Compañía dueña de los trámites. El Super Admin ve validaciones de todas las compañías: con ella el enlace
   * lleva `?t=` y el trámite se abre en el tenant correcto. Ausente = enlace sin `?t=`.
   */
  tenantId,
  /** Trámite del registro que se está viendo: sale primero y marcado «Este enlace». */
  currentId,
}: {
  procedures: AssociatedProcedureItem[];
  ariaLabel?: string;
  /** Compacto para celdas de tabla; detalle usa el layout ampliado. */
  compact?: boolean;
  collapsible?: boolean;
  defaultOpen?: boolean;
  linkable?: boolean;
  tenantId?: string | null;
  currentId?: string | null;
}) {
  const [open, setOpen] = useState(defaultOpen);
  const [verTodos, setVerTodos] = useState(false);
  const [busqueda, setBusqueda] = useState('');
  // ¿SuperAdmin? Se resuelve del JWT tras montar, igual que LOG QX y el listado de trámites.
  const [esAdmin, setEsAdmin] = useState(false);
  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setEsAdmin(isSuperAdmin(decodeJwtPayload(getToken())));
  }, []);

  if (procedures.length === 0) return null;

  const ordenados = ordenarTramites(procedures, currentId);
  const enlace = (p: AssociatedProcedureItem) => (linkable ? hrefTramite(p.instanceId, tenantId, esAdmin) : undefined);

  if (compact) {
    return (
      <div className="text-[10px] leading-snug opacity-80 space-y-0.5" aria-label={ariaLabel}>
        <span className="font-semibold opacity-70">Trámites:</span>
        <ul className="space-y-0.5" aria-label={ariaLabel}>
          {ordenados.map((p) => {
            const tipo = p.modalidad ? familiaLabel(p.modalidad) : null;
            return (
              <li key={p.instanceId}>
                <ProcedureLinkTag
                  href={enlace(p)}
                  className="block truncate underline"
                  style={{ color: 'var(--di-action)' }}
                  title={`${p.referenceNumber}${tipo ? ` · ${tipo}` : ''}${p.status ? ` (${estadoLabel(p.status)})` : ''}`}
                >
                  {p.referenceNumber}
                  {tipo ? ` · ${tipo}` : ''}
                </ProcedureLinkTag>
              </li>
            );
          })}
        </ul>
      </div>
    );
  }

  const termino = busqueda.trim().toLowerCase();
  const filtrados = termino
    ? ordenados.filter((p) => p.referenceNumber.toLowerCase().includes(termino))
    : ordenados;
  // Plegable: el botón de fuera ya es el que despliega, así que dentro se ven todos.
  const completa = collapsible || verTodos || termino !== '';
  const visibles = completa ? filtrados : filtrados.slice(0, TRAMITES_A_LA_VISTA);
  const conBuscador = procedures.length > TRAMITES_PARA_BUSCADOR;

  const buscador = conBuscador ? (
    <input
      type="search"
      value={busqueda}
      onChange={(e) => setBusqueda(e.target.value)}
      aria-label="Buscar por número de trámite"
      placeholder="Buscar FT…"
      className="w-full rounded-full border border-border bg-transparent px-3 py-1.5 text-xs sm:w-52"
    />
  ) : null;

  // Una línea por trámite; al desplegar, la lista se desplaza sola y no empuja el resto del detalle.
  const list = (
    <div className={completa ? 'max-h-56 overflow-y-auto' : undefined}>
      {visibles.length > 0 ? (
        <ul className="divide-y divide-border" aria-label={ariaLabel}>
          {visibles.map((p) => {
            const tipo = p.modalidad ? familiaLabel(p.modalidad) : null;
            const chip = estadoChipStyle(p.status);
            return (
              <li key={p.instanceId} className="flex min-h-11 flex-wrap items-center gap-x-2 gap-y-1 px-3 py-1.5">
                <ProcedureLinkTag
                  href={enlace(p)}
                  className="inline-flex min-h-8 w-[6.5rem] shrink-0 items-center gap-1.5 text-xs font-semibold"
                  style={{ color: 'var(--di-action)' }}
                  title={`ID: ${p.instanceId}`}
                >
                  {linkable ? <Icono nombre="externo" className="h-3 w-3 shrink-0" /> : null}
                  {p.referenceNumber}
                </ProcedureLinkTag>
                <span className="w-[5.5rem] text-xs text-foreground">{tipo}</span>
                {p.status ? (
                  <span
                    className="rounded-full border px-2.5 py-0.5 text-[11px] font-semibold"
                    style={{ background: chip.bg, color: chip.color, borderColor: chip.border }}
                  >
                    {estadoLabel(p.status)}
                  </span>
                ) : null}
                {currentId && p.instanceId === currentId ? (
                  <span className="ml-auto text-[11px] font-semibold" style={{ color: 'var(--di-action)' }}>
                    Este enlace
                  </span>
                ) : null}
              </li>
            );
          })}
        </ul>
      ) : (
        <p role="status" className="px-3 py-3 text-xs opacity-70">
          Ningún trámite coincide con la búsqueda.
        </p>
      )}
    </div>
  );

  if (!collapsible) {
    return (
      <div className="overflow-hidden rounded-xl border border-border bg-card">
        <div className="flex flex-wrap items-center justify-between gap-2 border-b border-border px-3 py-2">
          <p className="text-xs font-semibold text-foreground">Trámites asociados ({procedures.length})</p>
          {buscador}
        </div>
        {list}
        {procedures.length > TRAMITES_A_LA_VISTA && !termino ? (
          <button
            type="button"
            onClick={() => setVerTodos((prev) => !prev)}
            aria-expanded={verTodos}
            className="min-h-11 w-full border-t border-border text-xs font-semibold"
            style={{ color: 'var(--di-action)' }}
          >
            {verTodos ? 'Ver menos' : `Ver los ${procedures.length} trámites`}
          </button>
        ) : null}
      </div>
    );
  }

  // Barra del mockup de detalle: texto a la izquierda, CTA outlined a la derecha.
  return (
    <div className="rounded-xl border px-3 py-2.5" style={{ borderColor: 'var(--border)' }}>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <p className="text-[11px] opacity-70">
          {procedures.length} trámite{procedures.length === 1 ? '' : 's'} asociado
          {procedures.length === 1 ? '' : 's'} a esta identidad
        </p>
        <button
          type="button"
          onClick={() => setOpen((prev) => !prev)}
          className="inline-flex items-center rounded-full border px-3 py-1 text-[11px] font-semibold focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2"
          style={{
            borderColor: 'var(--di-action)',
            color: 'var(--di-action)',
            outlineColor: 'var(--di-action)',
          }}
          aria-expanded={open}
          aria-label={`Ver trámites asociados (${procedures.length})`}
        >
          Ver trámites ({procedures.length})
        </button>
      </div>
      {open && (
        <div className="mt-2 space-y-2">
          {buscador}
          {list}
        </div>
      )}
    </div>
  );
}

/** Une trámite primario + linkedProcedures sin duplicar el primario. */
export function buildAssociatedProcedures(opts: {
  instanceId?: string | null;
  referenceNumber?: string | null;
  modalidad?: string | null;
  status?: string | null;
  linkedProcedures?: LinkedProcedureRef[] | null;
}): AssociatedProcedureItem[] {
  const items: AssociatedProcedureItem[] = [];
  const seen = new Set<string>();

  if (opts.instanceId && opts.referenceNumber) {
    items.push({
      instanceId: opts.instanceId,
      referenceNumber: opts.referenceNumber,
      modalidad: opts.modalidad,
      status: opts.status ?? undefined,
      primary: true,
    });
    seen.add(opts.instanceId);
  }

  for (const lp of opts.linkedProcedures ?? []) {
    if (seen.has(lp.instanceId)) continue;
    seen.add(lp.instanceId);
    items.push({
      instanceId: lp.instanceId,
      referenceNumber: lp.referenceNumber,
      status: lp.status,
      modalidad: lp.modalidad,
    });
  }

  return items;
}

/** Enlace al trámite, o el mismo contenido sin enlace cuando no se puede abrir (modo consulta de red). */
function ProcedureLinkTag({ href, ...rest }: React.ComponentProps<'a'>) {
  return href ? <a href={href} {...rest} /> : <span {...rest} />;
}
