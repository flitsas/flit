// Lógica pura del panel «Qué se puede alegar» (HU #14613; con los argumentos de DP 2.0). La API decide; aquí se traduce.
import { formatoFecha } from "@/lib/format/date";

export type MotivoDecisionDp = "Inactivo" | "Pagado" | "VentanaDescuento";

export interface MensajeMotivo {
  titulo: string;
  detalle: string;
}

const MOTIVOS: Record<MotivoDecisionDp, MensajeMotivo> = {
  Inactivo: { titulo: "El comparendo está inactivo", detalle: "No se puede enviar un derecho de petición sobre un comparendo inactivo." },
  Pagado: { titulo: "El comparendo ya está pagado", detalle: "Ya no hay nada que alegar: el pago cerró el caso." },
  VentanaDescuento: {
    titulo: "Esperar: se puede trasladar al conductor con descuento",
    detalle: "Mientras el descuento siga vigente conviene pasarle el comparendo al conductor en vez de alegar. Cuando el descuento termine, vuelve a mirar.",
  },
};

export const mensajeMotivo = (motivo: MotivoDecisionDp): MensajeMotivo => MOTIVOS[motivo];

/**
 * Pasa la razón de la API a lectura humana: las fechas aaaa-mm-dd salen como «09 de oct de 2026» y cada código de infracción
 * del comparendo (C35…) sale con su descripción, no solo el código.
 */
export function razonLegible(razon: string, infraccion: { codigo: string | null; descripcion: string | null } | null | undefined): string {
  const conFechas = razon.replace(/\b\d{4}-\d{2}-\d{2}\b/g, (f) => formatoFecha(f));
  const codigo = infraccion?.codigo?.trim();
  const descripcion = infraccion?.descripcion?.trim();
  if (!codigo || !descripcion) return conFechas;
  const patron = new RegExp(`\\b${codigo.replace(/[.*+?^${}()|[\]\\]/g, "\\$&")}\\b(?!\\s*\\()`, "gi");
  return conFechas.replace(patron, (m) => `${m} (${descripcion.replace(/\.$/, "")})`);
}

/** «C29 — Exceso de velocidad»; solo el código si no hay descripción; null si no hay código. */
export function infraccionConDescripcion(codigo: string | null | undefined, descripcion: string | null | undefined): string | null {
  const c = codigo?.trim();
  if (!c) return null;
  const d = descripcion?.trim();
  return d ? `${c} — ${d}` : c;
}
