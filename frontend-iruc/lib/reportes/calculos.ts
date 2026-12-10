import type { TotalesFila } from "./tipos";

/** Suma los totales de varias filas. El margen no se suma aquí: solo existe para quien tiene permiso de verlo. */
export function sumarTotales(filas: TotalesFila[]): TotalesFila {
  return filas.reduce<TotalesFila>(
    (acc, f) => ({
      consultas: acc.consultas + f.consultas,
      exitosas: acc.exitosas + f.exitosas,
      fallidas: acc.fallidas + f.fallidas,
      ingreso: acc.ingreso + f.ingreso,
    }),
    { consultas: 0, exitosas: 0, fallidas: 0, ingreso: 0 },
  );
}

/** Porcentaje entero de `parte` sobre `total`; 0 cuando no hay total. */
export function porcentaje(parte: number, total: number): number {
  return total > 0 ? Math.round((parte / total) * 100) : 0;
}
