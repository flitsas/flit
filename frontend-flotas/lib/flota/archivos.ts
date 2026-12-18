import { ApiError, API_PREFIX } from "@/lib/api";

/** Texto de un archivo de carga: CSV/TXT se lee en el navegador; un .xlsx lo convierte el servidor (primera hoja) al mismo formato. */
export async function leerArchivoComoTexto(archivo: File): Promise<string> {
  if (!/\.xlsx$/i.test(archivo.name)) return archivo.text();
  const respuesta = await fetch(`${API_PREFIX}/archivos/xlsx-a-csv`, {
    method: "POST",
    headers: { "Content-Type": "application/octet-stream" },
    body: archivo,
    cache: "no-store",
  });
  const datos = (await respuesta.json().catch(() => null)) as { texto?: string; title?: string; message?: string } | null;
  if (!respuesta.ok || typeof datos?.texto !== "string") throw new ApiError(respuesta.status, datos?.title ?? datos?.message ?? "No se pudo leer el archivo de Excel.");
  return datos.texto;
}

export type FiltrosVista = { q?: string; doc?: string; mes?: string; pilar?: string; frente?: string };

const consulta = (f: FiltrosVista) => {
  const qs = new URLSearchParams();
  if (f.q) qs.set("q", f.q);
  if (f.doc) qs.set("doc", f.doc);
  if (f.mes) qs.set("mes", f.mes);
  if (f.pilar) qs.set("pilar", f.pilar);
  if (f.frente) qs.set("frente", f.frente);
  const s = qs.toString();
  return s ? `?${s}` : "";
};

/** Enlaces de descarga: el navegador los pide con su sesión, igual que el resto de la API. */
export const enlaceExporte = (f: FiltrosVista) => `${API_PREFIX}/flota/exportar${consulta(f)}`;
export const enlaceConstanciaFlota = (f: FiltrosVista) => `${API_PREFIX}/flota/constancia${consulta(f)}`;
export const enlaceConstanciaPlaca = (placa: string) => `${API_PREFIX}/flota/vehiculos/${encodeURIComponent(placa)}/constancia`;
