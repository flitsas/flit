/**
 * Bug #15224 — cuánto le queda a una identidad aprobada. El servidor manda el fin de la vigencia (medianoche de
 * Colombia del día 30); aquí solo se cuentan los días que faltan, contando hoy.
 */
import type { BiometricValidation } from "@/lib/api/types/procedure-runtime";

/** Días que dura una identidad aprobada (espejo de `BiometricRules.VigenciaDias`). */
export const VIGENCIA_DIAS = 30;
/** Desde estos días la identidad está «por vencer» (espejo de `BiometricRules.VigenciaPorVencerDias`). */
export const POR_VENCER_DIAS = 7;

export type EstadoVigencia = "vigente" | "por_vencer" | "vence_hoy" | "vencida";

export interface Vigencia {
  estado: EstadoVigencia;
  /** Días que quedan contando hoy; 0 si ya venció. */
  dias: number;
  /** Último día en que sirve (o en que sirvió), «dd/mm/aaaa». */
  fecha: string;
}

const MS_DIA = 24 * 60 * 60 * 1000;
/** Colombia no tiene horario de verano. */
const DESFASE_COLOMBIA = 5 * 60 * 60 * 1000;

const diaColombia = (ms: number) => Math.floor((ms - DESFASE_COLOMBIA) / MS_DIA);

function fechaDeDia(dia: number): string {
  const [a, m, d] = new Date(dia * MS_DIA).toISOString().slice(0, 10).split("-");
  return `${d}/${m}/${a}`;
}

export function vigenciaDeIdentidad(
  v: Pick<BiometricValidation, "status" | "vigenciaHasta" | "vencidaPorAdminAt">,
  ahora: number = Date.now(),
): Vigencia | null {
  if (v.status !== "aprobado") return null;
  if (v.vencidaPorAdminAt) {
    return { estado: "vencida", dias: 0, fecha: fechaDeDia(diaColombia(Date.parse(v.vencidaPorAdminAt))) };
  }
  const fin = v.vigenciaHasta ? Date.parse(v.vigenciaHasta) : Number.NaN;
  if (Number.isNaN(fin)) return null;
  const ultimo = diaColombia(fin - 1);
  if (fin <= ahora) return { estado: "vencida", dias: 0, fecha: fechaDeDia(ultimo) };
  const dias = ultimo - diaColombia(ahora) + 1;
  const estado = dias <= 1 ? "vence_hoy" : dias <= POR_VENCER_DIAS ? "por_vencer" : "vigente";
  return { estado, dias, fecha: fechaDeDia(ultimo) };
}
