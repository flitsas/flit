import { apiFetch } from "@/lib/api";
import type { EstadoPilar } from "./pilares";

export interface Distribucion { vencidos: number; hasta7: number; hasta30: number; hasta60: number; mas60: number; sinFecha: number; noAplicaAun?: number }
export interface PorMes { mes: string; vencen: number }
export interface MesCalendario { mes: string; soat: number; rtm: number; total: number; esPico: boolean }
export interface PlacaVence { placa: string; vence: string | null; dias: number | null }
export interface MonitorDocumento { distribucion: Distribucion; meses: PorMes[]; proximas: PlacaVence[] }
export interface PlacaComparendos { placa: string; pendientes: number; valor: number; coactivo: number }
export interface PlacaImpuesto { placa: string; situacion: string | null; total: number | null }
export interface MonitorComparendos { estado: EstadoPilar; placasConPendientes: number; valor: number; coactivo: number; placas: PlacaComparendos[] }
export interface MonitorImpuesto { estado: EstadoPilar; placasConDeuda: number; total: number; coactivo: number; placas: PlacaImpuesto[] }

export interface AlertasPorFrente {
  bloqueados: number;
  soat: number;
  rtm: number;
  impuestos: number;
  multas: number;
}

export interface ResumenAmpliado {
  bloqueados: number;
  preventivos: number;
  alDia: number;
  sinConciliar: number;
  deudaTotal: number;
  deudaComparendos: number;
  deudaImpuestos: number;
  valorActivos: number;
  mesPico: MesCalendario | null;
}

export interface FilaMatrizDeuda {
  frente: string;
  area: string;
  concepto: string;
  detalle: string;
  placas: number;
  valor: number | null;
  severidad: "danger" | "warning" | "success";
}

export interface ImpuestoDistribucion {
  alDia: number;
  conDeuda: number;
  coactivo: number;
  noAplica: number;
  sinCobertura: number;
  sinConsultar: number;
}

export interface MultasDistribucion {
  sinMultas: number;
  ordinarios: number;
  coactivo: number;
}

export interface Monitores {
  hoy: string;
  evaluadas: number;
  truncada: boolean;
  pilares: boolean;
  resumen: { vehiculos: number; alDia: number; sinFechas: number; soatVencidos: number; rtmVencidos: number };
  alertasPorFrente?: AlertasPorFrente;
  resumenAmpliado?: ResumenAmpliado;
  calendario12m?: MesCalendario[];
  matrizDeuda?: FilaMatrizDeuda[];
  impuestoDistribucion?: ImpuestoDistribucion | null;
  multasDistribucion?: MultasDistribucion | null;
  soat: MonitorDocumento;
  rtm: MonitorDocumento;
  comparendos: MonitorComparendos | null;
  impuesto: MonitorImpuesto | null;
}

export const cargarMonitores = (signal?: AbortSignal) => apiFetch<Monitores>("/flota/monitores", { signal });

export const TRAMOS: { clave: keyof Distribucion; etiqueta: string; tono: "danger" | "warning" | "success" | "neutral" }[] = [
  { clave: "vencidos", etiqueta: "Vencidos", tono: "danger" },
  { clave: "hasta7", etiqueta: "0 a 7 días", tono: "danger" },
  { clave: "hasta30", etiqueta: "8 a 30 días", tono: "warning" },
  { clave: "hasta60", etiqueta: "31 a 60 días", tono: "neutral" },
  { clave: "mas60", etiqueta: "Más de 60 días", tono: "success" },
  { clave: "sinFecha", etiqueta: "Sin fecha", tono: "neutral" },
];

/** Porcentaje entero de `parte` sobre `total` (0 si no hay total). */
export const porcentaje = (parte: number, total: number) => (total > 0 ? Math.round((parte / total) * 100) : 0);

const MESES = ["ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sep", "oct", "nov", "dic"];
export const nombreMes = (aaaamm: string) => {
  const [a, m] = aaaamm.split("-");
  return `${MESES[Number(m) - 1] ?? m} ${a}`;
};
