import type { AlcanceReporte } from "./tipos";

/**
 * Quién ve qué en Reportes: la única decisión sobre dinero de la pantalla.
 * - Super Admin de FLIT: todo (incluido costo y margen, que ya decide `alcance`).
 * - Administrador de la compañía: precios, valor cobrado, consumo por usuario, «Mi cupo» y recargas.
 * - Usuario común: nada de lo anterior (ni pestaña, ni columna, ni tarjeta).
 * El servidor aplica la misma regla; esto solo evita ofrecer lo que de todos modos respondería 403 o vacío.
 */
export interface VisibilidadReportes {
  superAdmin: boolean;
  verDinero: boolean;
  /** «Mi cupo» es de la compañía de quien entra: el Super Admin no tiene una propia. */
  verMiCupo: boolean;
}

export function visibilidadDe(alcance: AlcanceReporte, verDinero?: boolean): VisibilidadReportes {
  const superAdmin = alcance === "todas";
  const dinero = verDinero ?? superAdmin;
  return { superAdmin, verDinero: dinero, verMiCupo: dinero && !superAdmin };
}
