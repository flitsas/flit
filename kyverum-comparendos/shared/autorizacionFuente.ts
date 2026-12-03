/** Convierte el archivo público de ubicaciones autorizadas a las filas que guarda la plataforma. */
import type { Ubicacion } from "./autorizacion";

type Fuente = { timestamp?: number; results?: { codigo_solicitud?: string; jurisdiccion?: string; fecha_aprobacion?: string; tercero_solicitante?: string; departamento?: string; municipio?: string; ubicaciones?: Record<string, unknown>[] }[] };
/** «10/12/2018» o «10/12/2018 - 18:41» a AAAA-MM-DD. */
const dia = (value: unknown): string | null => {
  const m = typeof value === "string" ? /^(\d{2})\/(\d{2})\/(\d{4})/.exec(value.trim()) : null;
  return m ? `${m[3]}-${m[2]}-${m[1]}` : null;
};
const texto = (value: unknown) => (typeof value === "string" && value.trim() && value.trim() !== "None" ? value.trim() : null);

/** Una coordenada dentro del territorio colombiano; lo demás es un dato mal digitado. */
const coordenada = (value: unknown, tope: number): number | null => {
  const n = typeof value === "number" ? value : Number.NaN;
  return Number.isFinite(n) && n !== 0 && (tope > 0 ? n > -4.5 && n < tope : n > -82 && n < tope) ? Math.round(n * 1e6) / 1e6 : null;
};
const velocidad = (value: unknown): string | null => { const t = texto(typeof value === "number" ? String(value) : value); return t && /\d/.test(t) ? t.slice(0, 20) : null; };

export function deFuente(fuente: Fuente): { corte: Date | null; ubicaciones: Ubicacion[] } {
  if (!Array.isArray(fuente?.results)) throw new Error("El archivo no tiene la forma esperada.");
  const ubicaciones: Ubicacion[] = [];
  for (const solicitud of fuente.results) {
    for (const item of solicitud.ubicaciones ?? []) {
      if (typeof item.id !== "number") continue;
      ubicaciones.push({
        id: item.id, solicitud: solicitud.codigo_solicitud ?? "", codigoUnico: texto(item.codigo_unico), departamento: solicitud.departamento ?? "", municipio: solicitud.municipio ?? "",
        jurisdiccion: solicitud.jurisdiccion ?? "", solicitante: solicitud.tercero_solicitante ?? "", direccion: texto(item.direccion) ?? "", codigo: texto(item.codigo), tecnologia: texto(item.tipo_tecnologia),
        estadoOperacion: texto(item.estado_operacion) ?? "", infracciones: Array.isArray(item.lista_infracciones) ? item.lista_infracciones.filter((value): value is string => typeof value === "string").map(value => value.toUpperCase()) : [],
        latitud: coordenada(item.latitud, 13.5), longitud: coordenada(item.longitud, -66), velocidad: velocidad(item.velocidad_maxima_permitida),
        aprobada: dia(solicitud.fecha_aprobacion), inicio: dia(item.ops_fecha_inicio_operacion), vence: dia(item.ops_fecha_vencimiento), prorroga: dia(item.fecha_finalizacion_prorroga),
      });
    }
  }
  return { corte: typeof fuente.timestamp === "number" ? new Date(fuente.timestamp * 1000) : null, ubicaciones };
}
