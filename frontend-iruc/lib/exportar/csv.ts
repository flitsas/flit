/**
 * Exportación CSV de las tablas de IRUC. Separador «;» y BOM UTF-8 para que Excel en Colombia
 * abra los acentos y las columnas sin importar. Solo se exporta lo que la tabla muestra con los
 * filtros aplicados.
 */

export interface ColumnaCsv<T> {
  titulo: string;
  valor: (fila: T) => string | number | null | undefined;
}

function celda(v: string | number | null | undefined): string {
  const texto = v === null || v === undefined ? "" : String(v);
  return /[";\n\r]/.test(texto) ? `"${texto.replace(/"/g, '""')}"` : texto;
}

/** Genera el texto CSV (sin descargar) para pruebas y para el botón. */
export function csvDesde<T>(columnas: readonly ColumnaCsv<T>[], filas: readonly T[]): string {
  const encabezado = columnas.map((c) => celda(c.titulo)).join(";");
  const cuerpo = filas.map((f) => columnas.map((c) => celda(c.valor(f))).join(";"));
  return [encabezado, ...cuerpo].join("\r\n");
}

/** Descarga el CSV en el navegador con el nombre dado (p. ej. `historial-consultas-2026-12-10.csv`). */
export function descargarCsv(nombre: string, contenido: string): void {
  const blob = new Blob(["﻿", contenido], { type: "text/csv;charset=utf-8" });
  const url = URL.createObjectURL(blob);
  const enlace = document.createElement("a");
  enlace.href = url;
  enlace.download = nombre;
  document.body.appendChild(enlace);
  enlace.click();
  enlace.remove();
  URL.revokeObjectURL(url);
}

/** Fecha de hoy en `yyyy-mm-dd` (hora local) para nombrar el archivo. */
export function sufijoFecha(hoy: Date = new Date()): string {
  const p = (n: number) => String(n).padStart(2, "0");
  return `${hoy.getFullYear()}-${p(hoy.getMonth() + 1)}-${p(hoy.getDate())}`;
}
