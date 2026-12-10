/** Formatos de presentación de IRUC: fecha DD/MM/YYYY HH:mm (hora de Bogotá, sin segundos) y pesos colombianos. */
const ZONA = "America/Bogota";

export function formatearFechaHora(iso: string): string {
  const partes = new Intl.DateTimeFormat("es-CO", {
    timeZone: ZONA,
    day: "2-digit",
    month: "2-digit",
    year: "numeric",
    hour: "2-digit",
    minute: "2-digit",
    hour12: false,
  }).formatToParts(new Date(iso));
  const p = (t: string) => partes.find((x) => x.type === t)?.value ?? "";
  const hora = p("hour") === "24" ? "00" : p("hour");
  return `${p("day")}/${p("month")}/${p("year")} ${hora}:${p("minute")}`;
}

/** Día calendario (YYYY-MM-DD) en hora de Bogotá, para comparar con los filtros por fecha. */
export function diaDeBogota(iso: string): string {
  const partes = new Intl.DateTimeFormat("en-CA", { timeZone: ZONA, year: "numeric", month: "2-digit", day: "2-digit" }).format(new Date(iso));
  return partes;
}

export function formatearPesos(valor: number): string {
  return new Intl.NumberFormat("es-CO", { style: "currency", currency: "COP", maximumFractionDigits: 0 }).format(valor);
}

export function formatearNumero(valor: number): string {
  return new Intl.NumberFormat("es-CO").format(valor);
}

/** Solo dígitos: lo que se guarda en un campo de dinero, sin puntos, comas ni símbolos. */
export function soloDigitos(valor: string): string {
  return valor.replace(/\D/g, "");
}

/** Lo que se ve en un campo de pesos mientras se escribe: "1200" → "1.200". Vacío si no hay dígitos. */
export function formatearEntradaPesos(digitos: string): string {
  const limpio = soloDigitos(digitos);
  return limpio ? new Intl.NumberFormat("es-CO").format(Number(limpio)) : "";
}
