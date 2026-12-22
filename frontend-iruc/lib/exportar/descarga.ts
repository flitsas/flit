/** Descarga un archivo binario en el navegador (p. ej. el .xlsx del reporte detallado). */
export function descargarArchivo(nombre: string, contenido: Uint8Array<ArrayBuffer>, mime: string): void {
  descargarBlob(nombre, new Blob([contenido], { type: mime }));
}

/** Descarga un `Blob` ya armado (p. ej. el PDF que genera el servidor). */
export function descargarBlob(nombre: string, blob: Blob): void {
  const url = URL.createObjectURL(blob);
  const enlace = document.createElement("a");
  enlace.href = url;
  enlace.download = nombre;
  document.body.appendChild(enlace);
  enlace.click();
  enlace.remove();
  URL.revokeObjectURL(url);
}

/** Rango de fechas (yyyy-mm-dd, hora local) para los periodos rápidos del reporte. Vacío = sin acotar. */
export function rangoDePeriodoRapido(periodo: "hoy" | "7dias" | "30dias" | "todo", hoy: Date = new Date()): { desde: string; hasta: string } {
  const p = (n: number) => String(n).padStart(2, "0");
  const fmt = (d: Date) => `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}`;
  if (periodo === "todo") return { desde: "", hasta: "" };
  const dias = periodo === "hoy" ? 0 : periodo === "7dias" ? 6 : 29;
  const desde = new Date(hoy.getFullYear(), hoy.getMonth(), hoy.getDate() - dias);
  return { desde: fmt(desde), hasta: fmt(hoy) };
}
