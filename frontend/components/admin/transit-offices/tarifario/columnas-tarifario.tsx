import type { ReactNode } from "react";
import { StatusBadge, type StatusTone } from "@/components/atom/StatusBadge";
import type { CellAlign } from "@/components/atom/DataTable";
import type { OrigenRegistro, OtTariffRow } from "@/lib/api/admin-ot-tarifario";
import { formatCOP, groupThousands } from "@/lib/format/currency";
import { formatFechaHora } from "@/lib/format/date";
import type { ColumnaFiltro } from "@/lib/tablas/filtrar-filas";

/**
 * Las 21 columnas de la plantilla del tarifario (HU #15295 §7.1). Única definición: de aquí salen la tabla, sus filtros,
 * las secciones del modal de la fila y el nombre de la columna en el detalle de celdas con error.
 */
export interface ColumnaTarifario {
  id: keyof OtTariffRow;
  letra: string;
  encabezado: string;
  /** Lo mismo que pinta la celda, sin distintivos. También es el valor por el que se filtra. */
  texto: (fila: OtTariffRow) => string;
  /** Contenido de la celda; salvo en la primera columna, precedido de su {@link RotuloMovil}. */
  celda: (fila: OtTariffRow) => ReactNode;
  alineacion: CellAlign;
  /** Cómo se filtra la columna; las opciones de «seleccion» salen de las filas del año. */
  filtro: "texto" | "seleccion";
}

const VACIO = "—";
export const SIN_TIPO_ACTIVO = "SIN TIPO ACTIVO";
export const VARIANTE = "VARIANTE";
const FILA_BASE = "Fila base";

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

/** La fila puede usarse al cotizar por su tipo y variante, tenga o no TOTAL. */
export const seUsaAlCotizar = (fila: OtTariffRow): boolean => fila.variant === "" && fila.procedureTypeId !== null;

/** Única regla de «se puede cotizar»: manda el servidor y, si no lo dice, fila base con tipo activo y TOTAL mayor que 0. */
export const esCotizable = (fila: OtTariffRow): boolean =>
  fila.isQuotable ?? (seUsaAlCotizar(fila) && (fila.totalCop ?? 0) > 0);

/** `TRASPASO · Fila base · CARRO`: cómo se nombra una fila en su acción y en su modal. */
export const nombreFila = (fila: OtTariffRow): string =>
  [fila.templateProcedureCode, fila.variant || FILA_BASE, fila.vehicleClassCode].join(" · ");

/**
 * Nombre de la columna dentro de la tarjeta (menos de 1024 px). `DataTable` solo rotula las celdas cuando el encabezado es
 * texto, y con filtro es un botón.
 */
export function RotuloMovil({ children }: { children: string }) {
  return (
    <span className="mr-auto max-w-[55%] shrink-0 text-left text-xs font-medium text-[color:var(--di-text-tertiary)] lg:hidden">
      {children}
    </span>
  );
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
  opciones: { celda?: (fila: OtTariffRow) => ReactNode; alineacion?: CellAlign; filtro?: "seleccion" } = {},
): ColumnaTarifario {
  const contenido = opciones.celda ?? texto;
  // La primera celda es el título de la tarjeta.
  const celda =
    letra === "A"
      ? contenido
      : (fila: OtTariffRow) => (
          <>
            <RotuloMovil>{encabezado}</RotuloMovil>
            {contenido(fila)}
          </>
        );
  return {
    id,
    letra,
    encabezado,
    texto,
    celda,
    alineacion: opciones.alineacion ?? "left",
    filtro: opciones.filtro ?? "texto",
  };
}

type CampoTexto = "templateProcedureCode" | "procedureName" | "documentName" | "sourcePage" | "observation";
const deTexto = (letra: string, encabezado: string, id: CampoTexto) =>
  columna(letra, encabezado, id, (f) => f[id] || VACIO);

type CampoDinero = Extract<keyof OtTariffRow, `${string}Cop`>;
const deDinero = (letra: string, encabezado: string, id: CampoDinero, sinValor: string) =>
  columna(letra, encabezado, id, (f) => (f[id] === null ? sinValor : formatCOP(f[id])), { alineacion: "right" });
const deConcepto = (letra: string, encabezado: string, id: CampoDinero) => deDinero(letra, encabezado, id, "NO APLICA");

export const COLUMNAS_TARIFARIO: readonly ColumnaTarifario[] = [
  deTexto("A", "CÓDIGO TRÁMITE", "templateProcedureCode"),
  deTexto("B", "TRÁMITE", "procedureName"),
  columna("C", "VARIANTE", "variant", (f) => f.variant || FILA_BASE, {
    filtro: "seleccion",
    celda: (f) => (f.variant ? conDistintivo(f.variant, "No se cotiza", "info") : FILA_BASE),
  }),
  columna("D", "CLASE", "vehicleClassCode", (f) => f.vehicleClassCode || VACIO, { filtro: "seleccion" }),
  deTexto("E", "NOMBRE EN EL DOCUMENTO", "documentName"),
  columna("F", "TIPO EN FLIT", "flitTypeRaw", (f) => f.flitTypeRaw, {
    filtro: "seleccion",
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
    filtro: "seleccion",
    celda: (f) => <StatusBadge label={f.controlStatus} tone={TONO_CONTROL.get(f.controlStatus) ?? "neutral"} />,
  }),
  deTexto("T", "PÁGINA", "sourcePage"),
  deTexto("U", "OBSERVACIÓN", "observation"),
];

/** Filtros de una tabla; las opciones de selección son los valores que hay en sus filas. */
export const filtrosDe = <T,>(
  columnas: readonly { id: string; encabezado: string; filtro: "texto" | "seleccion"; texto: (fila: T) => string }[],
  filas: readonly T[],
): ColumnaFiltro[] =>
  columnas.map(({ id, encabezado, filtro, texto }) => ({
    id,
    label: encabezado,
    tipo: filtro,
    opciones:
      filtro === "seleccion"
        ? [...new Set(filas.map(texto))].sort((a, b) => a.localeCompare(b, "es")).map((v) => ({ value: v, label: v }))
        : undefined,
  }));

/** Cómo llegó al tarifario una fila o un cobro. */
export const ORIGEN: Record<OrigenRegistro, { label: string; tone: StatusTone }> = {
  import: { label: "Importada", tone: "neutral" },
  manual: { label: "Manual", tone: "info" },
  import_edited: { label: "Importada y editada", tone: "info" },
};

/** Origen de una fila o un cobro y, si se hizo a mano, cuándo cambió por última vez. */
export function CeldaOrigen({ origin, updatedAt }: { origin: OrigenRegistro; updatedAt?: string | null }) {
  return (
    <span className="inline-flex flex-col items-start gap-1">
      <StatusBadge {...ORIGEN[origin]} />
      {origin !== "import" && updatedAt && (
        <span className="text-xs text-[color:var(--di-text-tertiary)]">{`Último cambio: ${formatFechaHora(updatedAt)}`}</span>
      )}
    </span>
  );
}

/** No es de la plantilla: solo se monta si el servidor informa el origen de las filas (HU #15319). */
export const COLUMNA_ORIGEN = columna("", "Origen", "origin", (f) => (f.origin ? ORIGEN[f.origin].label : VACIO), {
  filtro: "seleccion",
  celda: (f) => (f.origin ? <CeldaOrigen origin={f.origin} updatedAt={f.updatedAt} /> : VACIO),
});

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
