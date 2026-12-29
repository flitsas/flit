import type { ReactNode } from "react";
import { StatusBadge, type StatusTone } from "@/components/atom/StatusBadge";
import type { CellAlign } from "@/components/atom/DataTable";
import type { OtTariffRow } from "@/lib/api/admin-ot-tarifario";
import { formatCOP, groupThousands } from "@/lib/format/currency";

/**
 * Las 21 columnas de la plantilla del tarifario (HU #15295 §7.1). Única definición: de aquí salen la tabla y el nombre
 * de la columna en el detalle de celdas con error.
 */
export interface ColumnaTarifario {
  id: keyof OtTariffRow;
  letra: string;
  encabezado: string;
  /** Lo mismo que pinta la celda, sin distintivos. */
  texto: (fila: OtTariffRow) => string;
  celda: (fila: OtTariffRow) => ReactNode;
  alineacion: CellAlign;
}

const VACIO = "—";
const SIN_TIPO_ACTIVO = "SIN TIPO ACTIVO";
const VARIANTE = "VARIANTE";

const TONO_CONTROL = new Map<string, StatusTone>([
  ["OK", "success"],
  ["SIN DESGLOSE", "info"],
  ["TOTAL EN CERO", "warning"],
  ["REVISAR", "warning"],
  ["FALTA TOTAL", "danger"],
]);

/** Cantidad con separador de miles: `2000 → "2.000"`. */
export const cantidad = (n: number): string => groupThousands(String(n));

/** `1 fila`, `2 filas`: cantidad con su sustantivo en singular o plural. */
export const contar = (n: number, singular: string, plural: string): string =>
  `${cantidad(n)} ${n === 1 ? singular : plural}`;

export function tipoNoReconocido(fila: OtTariffRow): boolean {
  if (fila.flitTypeRecognized !== undefined) return !fila.flitTypeRecognized;
  return fila.procedureTypeId === null && fila.flitTypeRaw !== SIN_TIPO_ACTIVO && fila.flitTypeRaw !== VARIANTE;
}

function conDistintivo(texto: string, etiqueta: string, tono: StatusTone): ReactNode {
  return (
    <span className="inline-flex flex-wrap items-center gap-2">
      <span>{texto}</span>
      <StatusBadge label={etiqueta} tone={tono} />
    </span>
  );
}

function columna(
  letra: string,
  encabezado: string,
  id: keyof OtTariffRow,
  texto: (fila: OtTariffRow) => string,
  opciones: { celda?: (fila: OtTariffRow) => ReactNode; alineacion?: CellAlign } = {},
): ColumnaTarifario {
  return { id, letra, encabezado, texto, celda: opciones.celda ?? texto, alineacion: opciones.alineacion ?? "left" };
}

type CampoTexto = "templateProcedureCode" | "procedureName" | "vehicleClassCode" | "documentName" | "sourcePage" | "observation";
const deTexto = (letra: string, encabezado: string, id: CampoTexto) =>
  columna(letra, encabezado, id, (f) => f[id] || VACIO);

type CampoDinero = Extract<keyof OtTariffRow, `${string}Cop`>;
const deDinero = (letra: string, encabezado: string, id: CampoDinero, sinValor: string) =>
  columna(letra, encabezado, id, (f) => (f[id] === null ? sinValor : formatCOP(f[id])), { alineacion: "right" });
const deConcepto = (letra: string, encabezado: string, id: CampoDinero) => deDinero(letra, encabezado, id, "NO APLICA");

export const COLUMNAS_TARIFARIO: readonly ColumnaTarifario[] = [
  deTexto("A", "CÓDIGO TRÁMITE", "templateProcedureCode"),
  deTexto("B", "TRÁMITE", "procedureName"),
  columna("C", "VARIANTE", "variant", (f) => f.variant || "Fila base", {
    celda: (f) => (f.variant ? conDistintivo(f.variant, "No se cotiza", "info") : "Fila base"),
  }),
  deTexto("D", "CLASE", "vehicleClassCode"),
  deTexto("E", "NOMBRE EN EL DOCUMENTO", "documentName"),
  columna("F", "TIPO EN FLIT", "flitTypeRaw", (f) => f.flitTypeRaw, {
    celda: (f) => {
      if (f.flitTypeRaw === SIN_TIPO_ACTIVO) return <StatusBadge label={SIN_TIPO_ACTIVO} tone="warning" />;
      return tipoNoReconocido(f) ? conDistintivo(f.flitTypeRaw, "No reconocido", "warning") : f.flitTypeRaw;
    },
  }),
  deConcepto("G", "DERECHOS DEL ORGANISMO", "organismRightsCop"),
  deConcepto("H", "DERECHOS MINISTERIO", "ministryRightsCop"),
  deConcepto("I", "DERECHOS RUNT", "runtRightsCop"),
  deConcepto("J", "CUPL (MINISTERIO + RUNT EN UN COBRO)", "cuplCop"),
  deConcepto("K", "LICENCIA, TARJETA O LÁMINA", "licenseOrPlateCop"),
  deConcepto("L", "ESPECIE VENAL PLACA", "plateSpeciesCop"),
  deConcepto("M", "EXPEDICIÓN DE PLACA", "plateIssueCop"),
  deConcepto("N", "PERMISO PROVISIONAL SIN PLACA", "provisionalPermitCop"),
  deConcepto("O", "AUTOADHESIVOS (TAXI)", "taxiStickersCop"),
  deConcepto("P", "TARJETA DE OPERACIÓN", "operationCardCop"),
  deDinero("Q", "TOTAL", "totalCop", VACIO),
  deDinero("R", "SUMA DE CONCEPTOS", "conceptsSumCop", VACIO),
  columna("S", "CONTROL", "controlStatus", (f) => f.controlStatus, {
    celda: (f) => <StatusBadge label={f.controlStatus} tone={TONO_CONTROL.get(f.controlStatus) ?? "neutral"} />,
  }),
  deTexto("T", "PÁGINA", "sourcePage"),
  deTexto("U", "OBSERVACIÓN", "observation"),
];

/** Recuento de todas las filas del año, sin importar la página. */
export function recuentoFilas(filas: readonly OtTariffRow[]): string {
  const sinTipo = filas.filter((f) => f.flitTypeRaw === SIN_TIPO_ACTIVO).length;
  const variantes = filas.filter((f) => f.variant).length;
  const sinTotal = filas.filter((f) => !f.totalCop).length;
  return [
    contar(filas.length, "fila vigente", "filas vigentes"),
    `${cantidad(sinTipo)} ${SIN_TIPO_ACTIVO}`,
    `${cantidad(variantes)} con variante`,
    `${cantidad(sinTotal)} sin TOTAL (cero o vacío)`,
  ].join(" · ");
}
