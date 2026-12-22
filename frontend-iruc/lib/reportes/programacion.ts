/**
 * Envío por correo de una consulta guardada (Feature #15170): contrato de core-iruc bajo
 * `/api/v1/iruc/reportes` (HU #15172 a #15174) y las reglas que la pantalla comprueba antes de pedirlo.
 */
import { ApiError, apiFetch } from "../api";

export type Periodicidad = "semanal" | "mensual";

export interface MensajeEnvio {
  para: string[];
  cc: string[];
  asunto: string;
  cuerpo: string;
}

export interface GuardarProgramacion extends MensajeEnvio {
  periodicidad: Periodicidad;
  /** 1 lunes … 7 domingo (solo semanal). */
  diasSemana: number[];
  /** 1 a 28 (solo mensual). */
  diaMes: number | null;
  /** Hora en punto de Colombia, «HH:00». */
  hora: string;
}

export interface Programacion extends Omit<GuardarProgramacion, "cuerpo"> {
  consultaId: string;
  cuerpo: string | null;
  activa: boolean;
  proximaEjecucion: string | null;
  ultimoEnvio: string | null;
  todasLasCompanias: boolean;
  tenantId: string | null;
}

export interface TextoSugerido {
  asunto: string;
  cuerpo: string;
}

export interface ResultadoEnvio {
  /** `false` cuando no había filas: el correo no sale. */
  enviado: boolean;
  mensaje: string;
  para: string[];
  cc: string[];
}

export interface ProgramacionRepositorio {
  /** `null` si la consulta todavía no tiene envío programado. */
  obtener(consultaId: string): Promise<Programacion | null>;
  guardar(consultaId: string, datos: GuardarProgramacion): Promise<Programacion>;
  /** Deja de enviar sin borrar la programación. */
  pausar(consultaId: string): Promise<Programacion>;
  reanudar(consultaId: string): Promise<Programacion>;
  textoSugerido(): Promise<TextoSugerido>;
  /** Manda ya lo que se escribió; no guarda ni cambia la programación. */
  enviarAhora(consultaId: string, mensaje: MensajeEnvio): Promise<ResultadoEnvio>;
}

const ruta = (consultaId: string) => `/reportes/consultas-guardadas/${encodeURIComponent(consultaId)}`;

export const programacionEnvio: ProgramacionRepositorio = {
  obtener: async (consultaId) => {
    try {
      return await apiFetch<Programacion>(`${ruta(consultaId)}/programacion`);
    } catch (e) {
      // 404 con `errors.id` es que la consulta no existe: eso sí es una falla.
      if (e instanceof ApiError && e.status === 404 && !e.errores?.id) return null;
      throw e;
    }
  },
  guardar: (consultaId, datos) => apiFetch<Programacion>(`${ruta(consultaId)}/programacion`, { method: "PUT", body: datos }),
  pausar: (consultaId) => apiFetch<Programacion>(`${ruta(consultaId)}/programacion/pausa`, { method: "POST" }),
  reanudar: (consultaId) => apiFetch<Programacion>(`${ruta(consultaId)}/programacion/reanudacion`, { method: "POST" }),
  textoSugerido: () => apiFetch<TextoSugerido>("/reportes/programacion/texto-sugerido"),
  enviarAhora: (consultaId, mensaje) => apiFetch<ResultadoEnvio>(`${ruta(consultaId)}/enviar-ahora`, { method: "POST", body: mensaje }),
};

export const MAX_CORREOS = 10;
export const MAX_ASUNTO = 200;
export const MAX_CUERPO = 20_000;
export const HORAS = Array.from({ length: 24 }, (_, h) => `${String(h).padStart(2, "0")}:00`);
export const DIAS_MES = Array.from({ length: 28 }, (_, i) => i + 1);
export const DIAS_SEMANA = [
  { valor: 1, nombre: "Lunes", corto: "Lun" },
  { valor: 2, nombre: "Martes", corto: "Mar" },
  { valor: 3, nombre: "Miércoles", corto: "Mié" },
  { valor: 4, nombre: "Jueves", corto: "Jue" },
  { valor: 5, nombre: "Viernes", corto: "Vie" },
  { valor: 6, nombre: "Sábado", corto: "Sáb" },
  { valor: 7, nombre: "Domingo", corto: "Dom" },
];

/** Variables que el servidor reemplaza al enviar; `etiqueta` es como se le muestran a la persona. */
export const VARIABLES = [
  { clave: "{{consulta}}", etiqueta: "Nombre de la consulta", soloCuerpo: false },
  { clave: "{{fecha}}", etiqueta: "Fecha", soloCuerpo: false },
  { clave: "{{total}}", etiqueta: "Total de filas", soloCuerpo: false },
  { clave: "{{tabla}}", etiqueta: "Tabla de resultados", soloCuerpo: true },
] as const;

export const TABLA = "{{tabla}}";

/** Para la vista previa: cambia todo menos la tabla por valores de ejemplo. Lo que se guarda no se toca. */
export function conEjemplos(texto: string, ejemplos: { consulta: string; fecha: string; total: string }): string {
  return texto.replace(/\{\{(consulta|fecha|total)\}\}/g, (_, clave: keyof typeof ejemplos) => ejemplos[clave]);
}

/** Los mismos textos que responde el servidor. */
export const SIN_PARA = "Escribe al menos un Para.";
export const SIN_DIA = "Elige al menos un día.";
export const SIN_ASUNTO = `Escribe el asunto en una sola línea (máximo ${MAX_ASUNTO} caracteres).`;
export const DEMASIADOS_CORREOS = `Máximo ${MAX_CORREOS} correos entre Para y CC.`;
export const DEMASIADOS_ENVIOS = "Has hecho demasiados envíos en un minuto. Espera un momento e intenta de nuevo.";
export const PRIMERO_GUARDAR = "Para programar el envío, primero guárdala como propia.";

const CORREO = /^[^\s@,;]+@[^\s@,;]+\.[^\s@,;]+$/;

/** Parte lo escrito o pegado (coma, punto y coma, espacio o salto de línea) en correos únicos y en minúsculas. */
export function separarCorreos(texto: string): { validos: string[]; invalidos: string[] } {
  const unicos = [...new Set(texto.split(/[\s,;]+/).map((c) => c.trim().toLowerCase()).filter(Boolean))];
  return { validos: unicos.filter((c) => CORREO.test(c)), invalidos: unicos.filter((c) => !CORREO.test(c)) };
}

export const correoNoValido = (correos: string[]) => `Correo no válido: ${correos.join(", ")}.`;

/** Un campo de destinatarios: las fichas ya puestas y lo que todavía está escrito sin agregar. */
export interface CampoCorreos {
  correos: string[];
  texto: string;
}

export const sinCorreos: CampoCorreos = { correos: [], texto: "" };

/** Lo que de verdad se enviaría: lo escrito y sin agregar también cuenta. */
export function correosDe(campo: CampoCorreos): { correos: string[]; invalidos: string[] } {
  const escrito = separarCorreos(campo.texto);
  return { correos: [...new Set([...campo.correos, ...escrito.validos])], invalidos: escrito.invalidos };
}

export type ErroresEnvio = Partial<Record<"para" | "cc" | "diasSemana" | "diaMes" | "hora" | "periodicidad" | "asunto" | "cuerpo", string>>;

/** Valida el correo (destinatarios y asunto); una copia que ya está en Para no cuenta, como en el servidor. */
export function validarMensaje(para: CampoCorreos, cc: CampoCorreos, asunto: string, cuerpo: string) {
  const a = correosDe(para);
  const b = correosDe(cc);
  const copia = b.correos.filter((c) => !a.correos.includes(c));
  const errores: ErroresEnvio = {};
  if (a.invalidos.length) errores.para = correoNoValido(a.invalidos);
  else if (a.correos.length === 0) errores.para = SIN_PARA;
  else if (a.correos.length + copia.length > MAX_CORREOS) errores.para = DEMASIADOS_CORREOS;
  if (b.invalidos.length) errores.cc = correoNoValido(b.invalidos);
  if (!asunto.trim()) errores.asunto = SIN_ASUNTO;
  return { errores, mensaje: { para: a.correos, cc: copia, asunto: asunto.trim(), cuerpo } satisfies MensajeEnvio };
}

/** Errores por campo de un 400 del servidor. */
export function erroresDelServidor(error: unknown): ErroresEnvio {
  if (!(error instanceof ApiError) || error.status !== 400) return {};
  return Object.fromEntries(Object.entries(error.errores ?? {}).map(([campo, mensajes]) => [campo, mensajes[0]]));
}

/** «cada lunes y jueves a las 08:00» / «el día 15 de cada mes a las 08:00». */
export function describirCalendario(p: Pick<Programacion, "periodicidad" | "diasSemana" | "diaMes" | "hora">): string {
  if (p.periodicidad === "mensual") return `el día ${p.diaMes} de cada mes a las ${p.hora}`;
  const nombres = DIAS_SEMANA.filter((d) => p.diasSemana.includes(d.valor)).map((d) => d.nombre.toLowerCase());
  const lista = nombres.length > 1 ? `${nombres.slice(0, -1).join(", ")} y ${nombres.at(-1)}` : nombres[0];
  return `cada ${lista} a las ${p.hora}`;
}
