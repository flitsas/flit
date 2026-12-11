// Preferencia de columnas del Excel del lote (HU #14814; contrato F#14804 §2): GET y PUT /preferencias/excel-columnas.
// El usuario y la empresa salen del token; el cuerpo solo lleva los códigos. La API devuelve las columnas seleccionadas
// sobre el catálogo GLOBAL (todas si `guardada` es false) y el catálogo agrupado por fuente.
import { apiFetch } from "@/lib/api";
import type { ColumnasGrilla } from "@/lib/tablero/api";

export interface ColumnaExcel {
  /** Código estable (`placa`, `runt.marca`…); nunca el texto del encabezado. */
  codigo: string;
  titulo: string;
}

export interface GrupoColumnasExcel {
  /** `FIJAS`, código de fuente (`RUNT`, `SIMIT_PROPIETARIO`…) o `SIN_FUENTE`. */
  grupo: string;
  titulo: string;
  columnas: ColumnaExcel[];
}

/** Schema `PreferenciaColumnasExcel`. */
export interface PreferenciaColumnasExcel {
  /** false = sin preferencia guardada: `columnas` trae todas. */
  guardada: boolean;
  columnas: string[];
  actualizada_en: string | null;
  catalogo: GrupoColumnasExcel[];
}

const RUTA = "/preferencias/excel-columnas";

export function leerPreferenciaColumnas(signal?: AbortSignal): Promise<PreferenciaColumnasExcel> {
  return apiFetch<PreferenciaColumnasExcel>(RUTA, { signal, cache: "no-store" });
}

export function guardarPreferenciaColumnas(columnas: readonly string[]): Promise<PreferenciaColumnasExcel> {
  return apiFetch<PreferenciaColumnasExcel>(RUTA, { method: "PUT", body: { columnas } });
}

/** Grupos que se muestran en el selector: los fijos, «Otros» y las fuentes que consulta este lote, en orden de catálogo. */
export function gruposDelLote(catalogo: readonly GrupoColumnasExcel[], columnas: ColumnasGrilla): GrupoColumnasExcel[] {
  const fuentes = new Set<string>([...columnas.por_vehiculo, ...columnas.por_propietario, ...columnas.por_locatario]);
  return catalogo.filter((g) => g.grupo === "FIJAS" || g.grupo === "SIN_FUENTE" || fuentes.has(g.grupo));
}

/** Códigos de los grupos, en orden de catálogo. */
export function codigosDe(grupos: readonly GrupoColumnasExcel[]): string[] {
  return grupos.flatMap((g) => g.columnas.map((c) => c.codigo));
}
