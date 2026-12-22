/**
 * Cálculo de una recarga por valor pagado (demo, sección 5): valor ÷ precio pactado = consultas a sumar;
 * lo que sobra queda como saldo a favor. Es solo una vista previa: el backend hace el cálculo definitivo.
 */
export function calcularRecarga(valor: number, precio: number): { consultas: number; sobrante: number } | null {
  if (!Number.isFinite(valor) || !Number.isFinite(precio) || valor <= 0 || precio <= 0) return null;
  const consultas = Math.floor(valor / precio);
  return { consultas, sobrante: Math.round((valor - consultas * precio) * 100) / 100 };
}

/** Estado de la habilitación para el usuario: cuánto del cupo queda en lenguaje normal. */
export function leyendaCupo(restante: number, total: number): string {
  if (restante <= 0) return "Sin consultas disponibles";
  return `Quedan ${restante.toLocaleString("es-CO")} de ${total.toLocaleString("es-CO")}`;
}

/** Tope de destinatarios del aviso de recarga (el mismo del backend). */
export const MAX_DESTINATARIOS = 10;

const CORREO = /^[^\s@,;<>()"]+@[^\s@,;<>()"]+\.[^\s@,;<>()"]+$/;

/** El correo como lo guarda el backend (sin espacios, en minúsculas), o `null` si está mal formado. */
export function normalizarCorreo(valor: string): string | null {
  const limpio = valor.trim().toLowerCase();
  return limpio.length <= 320 && CORREO.test(limpio) ? limpio : null;
}
