/**
 * Excel de la consulta personalizada (HU #15169): solo los campos marcados y todas las filas del filtro. Se arma en el
 * navegador recorriendo las páginas del servidor (no hay ruta de exportación masiva); nada se guarda en el servidor.
 */
import { bogotaClock, buildXlsx, type XlsxCell } from "../exportar/xlsx";
import { CAMPOS_EN_PESOS, TEXTO_CAMPO, formatearDuracion, type Campo, type ConsultaPersonalizadaRepositorio, type FilaPersonalizada, type FiltrosApi } from "./consulta-personalizada";

const TAMANO_EXPORTE = 50;

const ANCHO: Record<Campo, number> = { fecha: 18, servicio: 36, resultado: 12, quienConsulto: 26, placa: 12, desde: 18, valorCobrado: 16, compania: 30, motivo: 32, ciclo: 18, duracion: 12, proveedor: 22, costoProveedor: 20, margen: 16 };

export async function todasLasFilas(repo: ConsultaPersonalizadaRepositorio, filtros: FiltrosApi, campos: readonly Campo[]): Promise<FilaPersonalizada[]> {
  // Por id: si entran consultas nuevas mientras se recorre, una fila puede correrse de página y llegar dos veces.
  const filas = new Map<string, FilaPersonalizada>();
  for (let pagina = 1; ; pagina++) {
    const r = await repo.ejecutar({ filtros, campos, pagina, tamano: TAMANO_EXPORTE });
    for (const f of r.filas) filas.set(f.id, f);
    if (r.filas.length === 0 || pagina * TAMANO_EXPORTE >= r.total) return [...filas.values()];
  }
}

export function excelDeConsulta(filas: readonly FilaPersonalizada[], campos: readonly Campo[]): Uint8Array<ArrayBuffer> {
  const celda = (campo: Campo, f: FilaPersonalizada): XlsxCell => {
    if (campo === "fecha") return bogotaClock(f.fecha ?? null);
    if (campo === "duracion") return f.duracion == null ? "" : formatearDuracion(f.duracion);
    if (CAMPOS_EN_PESOS.includes(campo)) return (f[campo] as number | null | undefined) ?? "";
    return (f[campo] as string | null | undefined) ?? "";
  };
  return buildXlsx({
    name: "Consulta personalizada",
    columns: campos.map((c) => ({ header: TEXTO_CAMPO[c], width: ANCHO[c] })),
    rows: filas.map((f) => campos.map((c) => celda(c, f))),
  });
}
