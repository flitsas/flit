import type { ReactNode } from "react";
import type { CellAlign } from "@/components/atom/DataTable";
import { StatusBadge, type StatusTone } from "@/components/atom/StatusBadge";
import {
  codigoError,
  esSinPermiso,
  mensajeErrorTarifario,
  type AplicaCobro,
  type CobroDelArchivo,
  type OtAdditionalCharge,
  type TipoValorCobro,
} from "@/lib/api/admin-ot-tarifario";
import { formatCOP } from "@/lib/format/currency";
import { formatFechaHora } from "@/lib/format/date";
import { ORIGEN } from "./columnas-tarifario";
import { textoPorcentaje } from "./interpretar-porcentaje";

export const TODAS_LAS_CLASES = "Todas";
const VACIO = "—";

export const APLICA: Record<AplicaCobro, { label: string; tone: StatusTone }> = {
  SI: { label: "Sí", tone: "info" },
  NO_APLICA: { label: "No aplica", tone: "neutral" },
  POR_CONFIRMAR: { label: "Por confirmar", tone: "warning" },
};

export const TIPO_VALOR: Record<TipoValorCobro, string> = {
  FIJO: "Fijo",
  POR_ANIO: "Por año",
  PORCENTAJE_AVALUO: "Porcentaje del avalúo",
  SEGUN_LIQUIDACION: "Según liquidación",
};

const claseCobro = (cobro: CobroDelArchivo): string =>
  cobro.vehicleClassCode === "TODAS" ? TODAS_LAS_CLASES : cobro.vehicleClassCode;

/** `0.01` → `1 % del avalúo`. */
export const textoTasa = (tasa: number): string => `${textoPorcentaje(tasa)} % del avalúo`;

/** Un importe que falta se lee «Valor por confirmar», nunca como cero. */
export function valorCobro({ applies, valueType, amountCop, rate }: CobroDelArchivo): string {
  if (applies === "NO_APLICA") return "No aplica";
  if (valueType === "FIJO" && amountCop !== null) return formatCOP(amountCop);
  if (valueType === "POR_ANIO" && amountCop !== null) return `${formatCOP(amountCop)} por año`;
  if (valueType === "PORCENTAJE_AVALUO" && rate !== null) return textoTasa(rate);
  return "Valor por confirmar";
}

/** `Derechos municipales · Traspasos · Todas`: concepto, trámites y clase son lo que distingue un cobro de otro. */
export const nombreCobro = (cobro: CobroDelArchivo): string =>
  [cobro.concept, cobro.proceduresText, claseCobro(cobro)].filter(Boolean).join(" · ");

export interface ColumnaCobro<T> {
  id: string;
  encabezado: string;
  filtro: "texto" | "seleccion";
  /** Valor por el que se filtra. */
  texto: (cobro: T) => string;
  celda?: (cobro: T) => ReactNode;
  alineacion?: CellAlign;
}

/** Columnas comunes a los cobros guardados y a los que trae un archivo. */
export const COLUMNAS_COBRO: readonly ColumnaCobro<CobroDelArchivo>[] = [
  { id: "concept", encabezado: "CONCEPTO", filtro: "texto", texto: (c) => c.concept },
  {
    id: "applies",
    encabezado: "¿APLICA?",
    filtro: "seleccion",
    texto: (c) => APLICA[c.applies].label,
    celda: (c) => <StatusBadge {...APLICA[c.applies]} />,
  },
  { id: "proceduresText", encabezado: "TRÁMITES", filtro: "texto", texto: (c) => c.proceduresText || VACIO },
  { id: "vehicleClassCode", encabezado: "CLASE", filtro: "seleccion", texto: claseCobro },
  { id: "valueType", encabezado: "TIPO DE VALOR", filtro: "seleccion", texto: (c) => TIPO_VALOR[c.valueType] },
  { id: "amountCop", encabezado: "VALOR", filtro: "texto", texto: valorCobro, alineacion: "right" },
  { id: "observation", encabezado: "OBSERVACIÓN", filtro: "texto", texto: (c) => c.observation || VACIO },
];

export const COLUMNAS_COBRO_VIGENTE: readonly ColumnaCobro<OtAdditionalCharge>[] = [
  ...COLUMNAS_COBRO,
  {
    id: "origin",
    encabezado: "Origen",
    filtro: "seleccion",
    texto: (c) => ORIGEN[c.origin].label,
    celda: (c) => (
      <span className="inline-flex flex-col items-start gap-1">
        <StatusBadge {...ORIGEN[c.origin]} />
        {c.origin !== "import" && c.updatedAt && (
          <span className="text-xs text-[color:var(--di-text-tertiary)]">{`Último cambio: ${formatFechaHora(c.updatedAt)}`}</span>
        )}
      </span>
    ),
  },
];

/** El cobro en memoria ya no es el del servidor: reintentar no sirve, hay que recargar. */
const COBRO_OBSOLETO = new Map([
  ["conflicto_concurrencia", "Otra persona cambió este cobro. Recarga para ver los datos actuales."],
  ["cobro_no_encontrado", "Este cobro ya no está vigente."],
]);

export interface ErrorCobro {
  mensaje: string;
  /** Solo queda recargar. */
  obsoleto: boolean;
  /** El servidor negó el permiso: al cerrar el modal, la pestaña queda sin acceso. */
  sinPermiso: boolean;
}

/** Error al guardar o retirar un cobro que ya existe. */
export function errorCobro(err: unknown, generico: string): ErrorCobro {
  const obsoleto = COBRO_OBSOLETO.get(codigoError(err) ?? "");
  return {
    mensaje: obsoleto ?? mensajeErrorTarifario(err, generico),
    obsoleto: obsoleto !== undefined,
    sinPermiso: esSinPermiso(err),
  };
}
