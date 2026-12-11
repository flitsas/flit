/** Texto de frescura de una lectura: «hace 5 segundos», «hace 2 minutos». */
export function textoHace(segundos: number): string {
  const s = Math.max(0, Math.floor(segundos));
  if (s < 60) return `hace ${s} ${s === 1 ? "segundo" : "segundos"}`;
  const m = Math.floor(s / 60);
  return `hace ${m} ${m === 1 ? "minuto" : "minutos"}`;
}
