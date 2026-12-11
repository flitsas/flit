// Catálogo de los 4 reportes de Impuestos (D-REPORTES; impuestos.v1.yaml 1.0.0, tag Reportes, enum TipoReporte). Los
// nombres de reporte y de cada valor de enum salen de `x-flit-etiquetas` del contrato; el front no redacta otros textos
// para esos valores. Topes de exportación: Excel 5000 y PDF 1000 filas (más ⇒ 422 TOPE_EXPORTACION, sin truncar).
import { CAMPOS_FALTANTES, CLASES_ERROR, ESTADOS_ITEM, ESTADOS_LIQUIDACION, RESULTADOS, TIPOS } from "@/lib/liquidaciones/estados";
import { rotular } from "@/lib/rotulos";

export type TipoReporte =
  | "detalle"
  | "lotes"
  | "deuda"
  | "errores"
  // E13 (plan E): reportes de flota.
  | "flota-runt"
  | "flota-liquidaciones"
  | "flota-datos-faltantes"
  | "flota-contacto"
  | "flota-pagos"
  | "flota-reprocesos";
export type GrupoReportes = "liquidaciones" | "flota";
export type FormatoExportacion = "excel" | "pdf";
export type FiltroReporte = "tipo" | "estado" | "departamento" | "usuario" | "placa";

export interface ReporteCatalogo {
  tipo: TipoReporte;
  /** x-flit-etiquetas de TipoReporte. */
  nombre: string;
  /** Trae documento y nombre del propietario (DA-7=b): aviso de Ley 1581. */
  contienePii: boolean;
  /** Filtros que aplican a este reporte (spec-visual §3.7: solo se pintan esos). */
  filtros: readonly FiltroReporte[];
  /** Grupo de pestañas (E13). */
  grupo: GrupoReportes;
  /**
   * Tope de filas por formato. Flota (D15, E14): Excel sin tope en la UI (el servidor parte en archivos de 50.000 y los
   * entrega en un .zip con el id de exportación) y PDF hasta 1.000.
   */
  topes: Readonly<Record<FormatoExportacion, number | null>>;
}

const TOPES_LIQUIDACIONES = { excel: 5000, pdf: 1000 } as const;
const TOPES_FLOTA = { excel: null, pdf: 1000 } as const;
const FILTROS_FLOTA: readonly FiltroReporte[] = ["departamento", "placa"];

export const REPORTES: readonly ReporteCatalogo[] = [
  { tipo: "detalle", nombre: "Detalle de liquidaciones", contienePii: true, filtros: ["tipo", "estado", "departamento", "usuario", "placa"], grupo: "liquidaciones", topes: TOPES_LIQUIDACIONES },
  { tipo: "lotes", nombre: "Resumen por lote", contienePii: false, filtros: ["tipo", "usuario"], grupo: "liquidaciones", topes: TOPES_LIQUIDACIONES },
  { tipo: "deuda", nombre: "Placas con deuda", contienePii: true, filtros: ["tipo", "departamento", "placa"], grupo: "liquidaciones", topes: TOPES_LIQUIDACIONES },
  { tipo: "errores", nombre: "Errores de liquidación", contienePii: true, filtros: ["tipo", "estado", "departamento", "usuario", "placa"], grupo: "liquidaciones", topes: TOPES_LIQUIDACIONES },
  // E13: ningún reporte de flota trae documento ni nombre del propietario (plan E).
  { tipo: "flota-runt", nombre: "Problemas RUNT", contienePii: false, filtros: FILTROS_FLOTA, grupo: "flota", topes: TOPES_FLOTA },
  { tipo: "flota-liquidaciones", nombre: "Liquidaciones de flota", contienePii: false, filtros: FILTROS_FLOTA, grupo: "flota", topes: TOPES_FLOTA },
  { tipo: "flota-datos-faltantes", nombre: "Datos faltantes", contienePii: false, filtros: FILTROS_FLOTA, grupo: "flota", topes: TOPES_FLOTA },
  { tipo: "flota-contacto", nombre: "Dirección aplicada", contienePii: false, filtros: FILTROS_FLOTA, grupo: "flota", topes: TOPES_FLOTA },
  { tipo: "flota-pagos", nombre: "Estados de pago", contienePii: false, filtros: FILTROS_FLOTA, grupo: "flota", topes: TOPES_FLOTA },
  { tipo: "flota-reprocesos", nombre: "Historial de reprocesos", contienePii: false, filtros: FILTROS_FLOTA, grupo: "flota", topes: TOPES_FLOTA },
];

export const GRUPOS_REPORTES: ReadonlyArray<{ id: GrupoReportes; nombre: string }> = [
  { id: "liquidaciones", nombre: "Liquidaciones" },
  { id: "flota", nombre: "Flota" },
];

export const reportesDelGrupo = (grupo: GrupoReportes) => REPORTES.filter((r) => r.grupo === grupo);

/** E14: literal del PDF por encima del tope en los reportes de flota. */
export const TEXTO_TOPE_PDF_FLOTA = "El PDF admite hasta 1.000 filas. Usa Excel.";

export const REPORTE_POR_DEFECTO: TipoReporte = "detalle";

export function reporteDe(tipo: string | null | undefined): ReporteCatalogo {
  return REPORTES.find((r) => r.tipo === tipo) ?? (REPORTES[0] as ReporteCatalogo);
}

/** Máximo de filas por formato (impuestos.v1.yaml: /excel hasta 5000, /pdf hasta 1000). */
export const TOPE_EXPORTACION: Readonly<Record<FormatoExportacion, number>> = { excel: 5000, pdf: 1000 };
export const NOMBRE_FORMATO: Readonly<Record<FormatoExportacion, string>> = { excel: "Excel", pdf: "PDF" };

// ── x-flit-etiquetas de los enums que aparecen en las filas y en los filtros ─────────────────────────────────────────
// Una sola fuente: los mapas de lib/liquidaciones/estados.ts (literales de x-flit-etiquetas del contrato). Aquí solo se
// reexportan con el nombre que usa el módulo de reportes; no se vuelven a escribir.

/** TipoLiquidacion.x-flit-etiquetas. */
export const ETIQUETA_TIPO_LIQUIDACION: Readonly<Record<string, string>> = TIPOS;

/** EstadoLiquidacion.x-flit-etiquetas. */
export const ETIQUETA_ESTADO_LIQUIDACION: Readonly<Record<string, string>> = ESTADOS_LIQUIDACION;

/** EstadoItem en el orden del contrato (también es el orden del filtro «Estado»). */
export const ETIQUETA_ESTADO_ITEM: Readonly<Record<string, string>> = ESTADOS_ITEM;

/** ResultadoStatus.x-flit-etiquetas. */
export const ETIQUETA_RESULTADO: Readonly<Record<string, string>> = RESULTADOS;

/** ClaseError.x-flit-etiquetas. */
export const ETIQUETA_CLASE_ERROR: Readonly<Record<string, string>> = CLASES_ERROR;

/** CampoFaltante.x-flit-etiquetas. */
export const ETIQUETA_CAMPO_FALTANTE: Readonly<Record<string, string>> = CAMPOS_FALTANTES;

/** Opciones del filtro «Tipo» (SelectorSegmentado): vocabulario de pestañas de D-UI-PESTANAS. */
export const OPCIONES_TIPO: ReadonlyArray<{ valor: "" | "INDIVIDUAL" | "MASIVA"; label: string }> = [
  { valor: "", label: "Todas" },
  { valor: "INDIVIDUAL", label: "Por placa" },
  { valor: "MASIVA", label: "Masivas" },
];

/** Rótulo de un valor de enum de una columna del reporte; el desconocido, «Sin clasificar» (nunca el código). */
export function rotuloDeColumna(tipo: TipoReporte, clave: string, codigo: string): string | null {
  const respaldo =
    clave === "tipo"
      ? ETIQUETA_TIPO_LIQUIDACION
      : clave === "estado"
        ? tipo === "lotes"
          ? ETIQUETA_ESTADO_LIQUIDACION
          : ETIQUETA_ESTADO_ITEM
        : clave === "resultadoStatus"
          ? ETIQUETA_RESULTADO
          : clave === "errorClase"
            ? ETIQUETA_CLASE_ERROR
            : clave === "campoFaltante"
              ? ETIQUETA_CAMPO_FALTANTE
              : null;
  return respaldo ? rotular({ contexto: `columna ${clave} del reporte ${tipo}`, codigo, respaldo }) : null;
}

/** Columnas de fecha y de monto (formato §0.1). */
export const COLUMNAS_FECHA: ReadonlySet<string> = new Set(["creadaEn", "terminadaEn", "consultadaEn", "ultimaEjecucion", "fecha", "desde"]);
export const COLUMNAS_MONTO: ReadonlySet<string> = new Set([
  "totalAPagar",
  // Flota (E.2, E.5): null = «Sin dato», nunca $0.
  "totalAdeudado",
  "liquidadoInicial",
  "ultimoTotal",
  "descuentoInformado",
  "pagado",
]);

// ── Flota (E13): etiquetas de sus enums ──────────────────────────────────────────────────────────────────────────────
export const ETIQUETA_ESTADO_OBLIGACION: Readonly<Record<string, string>> = {
  ABIERTA: "Pendiente",
  PAGADA: "Pagada",
  SIN_OBLIGACION: "Sin obligación",
  INDETERMINADA: "Indeterminada",
  NO_LIQUIDABLE: "Deuda sin cuantificar",
};
export const ETIQUETA_SITUACION: Readonly<Record<string, string>> = {
  VENCIDA: "Vencida",
  POR_VENCER: "Recibo por vencer",
  CON_RECIBO_VIGENTE: "Con recibo vigente",
  SIN_FECHA_LIMITE: "Sin fecha límite del portal",
};
export const ETIQUETA_FUENTE_PAGO: Readonly<Record<string, string>> = {
  INFERIDO: "Inferido",
  PORTAL: "Informado por el portal",
  MANUAL: "Registrado a mano",
  IMPORTACION: "Registrado a mano",
};
const ETIQUETA_FLOTA: Readonly<Record<string, Readonly<Record<string, string>>>> = {
  situacion: ETIQUETA_SITUACION,
  fuentePago: ETIQUETA_FUENTE_PAGO,
  disparo: { CARGA: "Carga masiva", EXPRESS: "Express", REPROCESO: "Reproceso", LIQUIDAR_AHORA: "Liquidar ahora" },
  origen: { EXPRESS: "Express", LOTE: "Lote", AMBOS: "Lote y express", RUNT: "RUNT", CONFIGURACION: "Configuración", NINGUNO: "Ninguno" },
  capa: { RUNT: "RUNT", IMPUESTO: "Impuestos" },
};

/**
 * Celda de estado de «Estados de pago» (E9): «Pagada · Registrado a mano». Otras columnas de flota con enum, su etiqueta;
 * null si no aplica.
 */
export function rotuloFlota(tipo: TipoReporte, clave: string, codigo: string, fila: Readonly<Record<string, unknown>>): string | null {
  if (!tipo.startsWith("flota-")) return null;
  if (clave === "estado" && tipo === "flota-pagos") {
    const estado = rotular({ contexto: "estado de la obligación", codigo, respaldo: ETIQUETA_ESTADO_OBLIGACION });
    const fuente = typeof fila.fuentePago === "string" ? ETIQUETA_FUENTE_PAGO[fila.fuentePago] : null;
    return fuente ? `${estado} · ${fuente}` : estado;
  }
  const mapa = ETIQUETA_FLOTA[clave];
  return mapa ? rotular({ contexto: `columna ${clave} del reporte ${tipo}`, codigo, respaldo: mapa }) : null;
}
