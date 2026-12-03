// HU #14768 — agenda de consultas de Comparendos por compañía: validación y cuerpo del canal, igual que la pantalla
// «Consultas automáticas» de Comparendos (HU #13522), para que Trámites aplique los mismos límites que la API.
import type {
  ComparendosCanal as CanalConsulta,
  ComparendosCanalCuerpo,
  ComparendosEstadoConsultas as EstadoConsultas,
  ComparendosModoAgenda as ModoAgenda,
  ComparendosProveedor as ProveedorConsulta,
} from "@/lib/api/types";
import { formatFechaHora } from "@/lib/format/date";

export interface FormCanal {
  encendido: boolean;
  proveedor: string;
  modo: ModoAgenda;
  horas: string[];
  intervaloMinutos: string;
  desde: string;
  hasta: string;
  soloDiasHabiles: boolean;
}

export const INTERVALO_MINIMO = 30;

const HORA = /^([01]?\d|2[0-3]):([0-5]\d)$/;

/** «7:00» → «07:00»; null si no es una hora válida. */
export function normalizarHora(texto: string): string | null {
  const m = HORA.exec(texto.trim());
  return m ? `${m[1].padStart(2, "0")}:${m[2]}` : null;
}

/** Agrega una hora a la lista (normalizada, sin repetir y ordenada). Devuelve null si no es válida. */
export function agregarHora(horas: string[], texto: string): string[] | null {
  const h = normalizarHora(texto);
  if (!h) return null;
  return [...new Set([...horas, h])].sort();
}

export function formDeCanal(c: CanalConsulta): FormCanal {
  return {
    encendido: c.encendido,
    proveedor: c.proveedor ?? "",
    modo: c.modo,
    horas: [...c.horas].sort(),
    intervaloMinutos: c.intervaloMinutos ? String(c.intervaloMinutos) : "60",
    desde: c.desde ?? "06:00",
    hasta: c.hasta ?? "20:00",
    soloDiasHabiles: c.soloDiasHabiles,
  };
}

/** Lo que falta o está mal antes de guardar (los mismos límites que la API). */
export function erroresCanal(f: FormCanal, proveedores: ProveedorConsulta[], canal: string): string[] {
  const errores: string[] = [];
  const p = proveedores.find((x) => x.clave === f.proveedor);
  if (!f.proveedor) errores.push("Elige el proveedor.");
  else if (!p) errores.push("El proveedor ya no existe en este ambiente.");
  else if (!p.canales.includes(canal)) errores.push(`${p.nombre} no atiende este canal.`);
  else if (f.encendido && !p.conectado) errores.push(`${p.nombre} no está conectado: no se puede encender.`);
  if (f.modo === "HorasFijas") {
    if (f.horas.length === 0) errores.push("Agrega al menos una hora.");
    if (f.horas.length > 24) errores.push("Máximo 24 horas al día.");
  } else {
    const n = Number(f.intervaloMinutos);
    if (!Number.isInteger(n) || n < INTERVALO_MINIMO || n > 1440) errores.push(`El intervalo va de ${INTERVALO_MINIMO} minutos a 24 horas.`);
    const d = normalizarHora(f.desde);
    const h = normalizarHora(f.hasta);
    if (!d || !h) errores.push("Indica desde y hasta (HH:mm).");
    else if (h <= d) errores.push("«Hasta» debe ser posterior a «desde» en el mismo día.");
  }
  return errores;
}

/** Cuerpo del PUT …/comparendos/consultas/canales/{canal}. */
export function cuerpoCanal(f: FormCanal): ComparendosCanalCuerpo {
  return f.modo === "HorasFijas"
    ? { encendido: f.encendido, proveedor: f.proveedor, modo: f.modo, horas: f.horas, intervaloMinutos: null, desde: null, hasta: null, soloDiasHabiles: f.soloDiasHabiles }
    : {
        encendido: f.encendido,
        proveedor: f.proveedor,
        modo: f.modo,
        horas: [],
        intervaloMinutos: Number(f.intervaloMinutos),
        desde: normalizarHora(f.desde),
        hasta: normalizarHora(f.hasta),
        soloDiasHabiles: f.soloDiasHabiles,
      };
}

/** Proveedores que atienden un canal (los no conectados también, para mostrarlos deshabilitados con su motivo). */
export function proveedoresDelCanal(proveedores: ProveedorConsulta[], canal: string): ProveedorConsulta[] {
  return proveedores.filter((p) => p.canales.includes(canal));
}

/** «2026-10-13T13:00:00» (hora de Colombia, con o sin zona) → «13/10/2026 13:00». */
export function horaColombia(valor: string | null | undefined): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})/.exec(valor ?? "");
  if (!m) return "—";
  return `${m[3]}/${m[2]}/${m[1]} ${m[4]}:${m[5]}`;
}

/**
 * «Última» de un canal: «nunca» si no hubo una consulta programada (aunque haya un resultado de un ciclo manual); con
 * consulta, la fecha y su resultado («30/11/2026 08:00 · Exitosa»).
 */
export function ultimaConsultaTexto(c: Pick<CanalConsulta, "ultimaConsulta" | "ultimoResultado">): string {
  if (!c.ultimaConsulta) return "nunca";
  // Instante con su zona: se pasa a hora de Colombia.
  const fecha = formatFechaHora(c.ultimaConsulta, "");
  if (!fecha) return "nunca";
  return c.ultimoResultado ? `${fecha} · ${RESULTADO_CICLO[c.ultimoResultado] ?? c.ultimoResultado}` : fecha;
}

export const ESTADO_CONSULTAS: Record<EstadoConsultas, { etiqueta: string; tono: "success" | "warning" | "neutral" }> = {
  Activa: { etiqueta: "Activa", tono: "success" },
  Pausada: { etiqueta: "Pausada", tono: "warning" },
  Borrador: { etiqueta: "Sin activar", tono: "neutral" },
};

export const RESULTADO_CICLO: Record<string, string> = {
  Exitoso: "Exitosa",
  Parcial: "Parcial (algunas claves fallaron)",
  Fallido: "Fallida",
  EnCurso: "En curso",
};

/** Nombre legible del proveedor: los simulados se muestran como «Simulado (pruebas)». */
export function nombreProveedor(nombre: string): string {
  return /simulado/i.test(nombre) ? "Simulado (pruebas)" : nombre;
}

/** Horario legible de un canal: cuando («A las 07:00 y 13:00») y días («solo días hábiles» | «todos los días»). */
export function horarioCanal(
  c: Pick<CanalConsulta, "modo" | "horas" | "intervaloMinutos" | "desde" | "hasta" | "soloDiasHabiles">,
): { cuando: string; dias: string } {
  const dias = c.soloDiasHabiles ? "solo días hábiles" : "todos los días";
  if (c.modo === "HorasFijas") {
    const h = [...c.horas].sort();
    if (h.length === 0) return { cuando: "Sin horas", dias };
    const lista = h.length === 1 ? h[0] : `${h.slice(0, -1).join(", ")} y ${h[h.length - 1]}`;
    return { cuando: `A las ${lista}`, dias };
  }
  return { cuando: `Cada ${c.intervaloMinutos ?? "—"} min de ${c.desde ?? "—"} a ${c.hasta ?? "—"}`, dias };
}
