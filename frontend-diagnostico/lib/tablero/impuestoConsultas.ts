// B9/B10 (plan 2c, D10/D10.1): consultas de impuesto de una placa en el detalle de la celda y «Verificar pago», que publica
// una consulta nueva ignorando la regla del mismo día. Módulo único del contrato del BFF de Diagnóstico para estas rutas:
// mientras el OpenAPI de diagnostico no las publique, la forma sale del plan de corrección de flota; si difiere, se ajusta
// solo aquí.
import { apiFetch } from "@/lib/api";

export type EstadoConsultaImpuesto = "EN_CURSO" | "PENDIENTE" | "COMPLETADO" | "ERROR";

export interface ConsultaImpuesto {
  id: string;
  /** Fecha y hora de la consulta (ISO). */
  fecha: string;
  estado: EstadoConsultaImpuesto;
  /** true con deuda, false en paz y salvo, null sin resultado (en curso o error). */
  tiene_deuda: boolean | null;
  monto_total: number | null;
}

const seg = encodeURIComponent;

export const RUTAS_IMPUESTO = {
  consultas: (d: string, v: string) => `/diagnosticos/${seg(d)}/vehiculos/${seg(v)}/impuesto/consultas`,
  verificarPago: (d: string, v: string) => `/diagnosticos/${seg(d)}/vehiculos/${seg(v)}/impuesto/verificar-pago`,
} as const;

/** Consultas de impuesto de la placa, de la más reciente a la más antigua. */
export async function listarConsultasImpuesto(d: string, v: string, signal?: AbortSignal): Promise<ConsultaImpuesto[]> {
  const r = await apiFetch<{ items?: ConsultaImpuesto[] }>(RUTAS_IMPUESTO.consultas(d, v), { signal, cache: "no-store" });
  return r?.items ?? [];
}

/** POST «Verificar pago» (202): una consulta nueva que no aplica la regla del mismo día (B9). */
export const verificarPagoImpuesto = (d: string, v: string) => apiFetch<{ id?: string }>(RUTAS_IMPUESTO.verificarPago(d, v), { method: "POST" });
