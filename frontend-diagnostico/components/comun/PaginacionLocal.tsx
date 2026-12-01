"use client";

import { useMemo, useState } from "react";
import { PageNav } from "@flit/ui/PageNav";
import { PAGINACION_SELECT_CLS } from "@flit/ui/Pagination";
import { TAMANOS_DE_PAGINA, usePaginacion } from "@flit/ui/usePaginacion";

// HU #14807: paginación en el cliente para las tablas de Diagnóstico que ya tienen todas sus filas (la grilla del lote, el
// detalle de una consulta, la deuda del saneamiento) y las mostraban completas. Estado local (`usePaginacion` del kit): cambiar
// de página o de tamaño solo recorta el arreglo; no toca la URL, no navega y no vuelve a pedir datos al servidor. El control es
// el del kit —`PageNav` (primera, anterior, números, siguiente, última) y «Filas por página» 10/20/30/50 con la clase del
// selector de `Pagination`— con el resumen «Pág. X de Y» que pide la historia.

/** Por debajo de este número de filas no hay nada que paginar: el menor tamaño de página del kit (10). */
const MINIMO_PARA_PAGINAR: number = TAMANOS_DE_PAGINA[0];

export interface PaginacionLocal<T> {
  /** Filas de la página actual. */
  visibles: T[];
  /** Página actual (1-based), ya acotada a la última que existe. */
  pagina: number;
  paginas: number;
  tamano: number;
  total: number;
  irA: (pagina: number) => void;
  /** Cambia el tamaño, lo recuerda para la sesión (kit) y vuelve a la página 1. */
  cambiarTamano: (tamano: number) => void;
}

/**
 * Pagina un arreglo ya cargado. `clave` identifica **una** tabla para recordar su tamaño en la sesión
 * («diagnostico.<pantalla>.<tabla>»): dos tablas distintas nunca comparten clave, ni siquiera si las pinta el mismo
 * componente (p. ej. comparendos y vigencias), porque el tamaño elegido en una se aplicaría a la otra.
 * `reinicio` es la huella de los filtros de la tabla: cuando cambia, vuelve a la página 1 (una búsqueda nueva no abre en la
 * página 3). Si las filas se reducen sin cambio de filtro (un sondeo), la página se acota a la última que existe en vez de
 * dejar la tabla vacía.
 *
 * Uso de ejemplo:
 * ```tsx
 * const pg = usePaginacionLocal(vigencias, "diagnostico.detalle.vigencias");
 * <tbody>{pg.visibles.map(...)}</tbody>
 * <PaginadorLocal paginacion={pg} nombre="Vigencias pendientes" />
 * ```
 */
export function usePaginacionLocal<T>(filas: readonly T[], clave: string, reinicio?: string): PaginacionLocal<T> {
  const { page, pageSize, setPage, setPageSize } = usePaginacion(clave);
  // Ajuste durante el render (patrón de React para derivar estado de una prop): sin efecto ni un render de más en la página vieja.
  const [reinicioPrevio, setReinicioPrevio] = useState(reinicio);
  if (reinicioPrevio !== reinicio) {
    setReinicioPrevio(reinicio);
    if (page !== 1) setPage(1);
  }
  const total = filas.length;
  const paginas = Math.max(1, Math.ceil(total / pageSize));
  const pagina = Math.min(Math.max(1, page), paginas);
  const visibles = useMemo(() => filas.slice((pagina - 1) * pageSize, pagina * pageSize), [filas, pagina, pageSize]);
  return { visibles, pagina, paginas, tamano: pageSize, total, irA: setPage, cambiarTamano: setPageSize };
}

/**
 * Pie de paginación de una tabla paginada con {@link usePaginacionLocal}. Solo aparece con más filas que el menor tamaño de
 * página (con 10 o menos no hay nada que paginar ni que elegir); el vacío, la carga y el error siguen siendo los de la tabla.
 * `nombre` es el de la tabla: nombra la navegación («Paginación de …») y el selector, para distinguir varias en una pantalla.
 */
export function PaginadorLocal<T>({ paginacion, nombre }: { paginacion: PaginacionLocal<T>; nombre: string }) {
  if (paginacion.total <= MINIMO_PARA_PAGINAR) return null;
  return (
    <div className="kit-paginacion flex flex-wrap items-center justify-between gap-4">
      <label className="flex items-center gap-2 pt-4 text-[0.8125rem] text-[color:var(--di-text-tertiary)]">
        Filas por página
        <select
          value={paginacion.tamano}
          onChange={(e) => paginacion.cambiarTamano(Number(e.target.value))}
          className={PAGINACION_SELECT_CLS}
          aria-label={`Filas por página de ${nombre}`}
        >
          {TAMANOS_DE_PAGINA.map((n) => (
            <option key={n} value={n}>
              {n}
            </option>
          ))}
        </select>
      </label>
      <PageNav
        page={paginacion.pagina}
        totalPages={paginacion.paginas}
        resumen={`Pág. ${paginacion.pagina} de ${paginacion.paginas}`}
        ariaLabel={`Paginación de ${nombre}`}
        onPageChange={paginacion.irA}
        className="flex-1"
      />
    </div>
  );
}
