/** Porcentaje entero de `parte` sobre `total`; 0 cuando no hay total. */
export function porcentaje(parte: number, total: number): number {
  return total > 0 ? Math.round((parte / total) * 100) : 0;
}
