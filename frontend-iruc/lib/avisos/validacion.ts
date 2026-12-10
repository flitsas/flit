import { PLANTILLA_VACIA, VARIABLES_AVISO, type ErroresPlantilla, type PlantillaAviso } from "./tipos";

const PATRON_VARIABLE = /\{\{\s*([^{}]*?)\s*\}\}/g;
const CORREO = /^[^\s@,]+@[^\s@,]+\.[^\s@,]+$/;
const CONOCIDAS = new Set<string>(VARIABLES_AVISO.map((v) => v.nombre));

/** Variables `{{nombre}}` usadas en un texto que el sistema no conoce (sin repetir, en orden de aparición). */
export function variablesDesconocidas(texto: string): string[] {
  const vistas: string[] = [];
  for (const m of texto.matchAll(PATRON_VARIABLE)) {
    const nombre = m[1];
    if (!CONOCIDAS.has(nombre) && !vistas.includes(nombre)) vistas.push(nombre);
  }
  return vistas;
}

export function partirCorreos(valor: string): string[] {
  return valor
    .split(",")
    .map((c) => c.trim())
    .filter(Boolean);
}

/** Reemplaza las variables conocidas con los datos de muestra; las desconocidas quedan tal cual para que se vean. */
export function reemplazarConMuestra(texto: string): string {
  return texto.replace(PATRON_VARIABLE, (completo, nombre: string) => {
    const v = VARIABLES_AVISO.find((x) => x.nombre === nombre);
    return v ? v.muestra : completo;
  });
}

/** Errores por campo; vacío = la plantilla se puede guardar. */
export function validarPlantilla(p: PlantillaAviso = PLANTILLA_VACIA): ErroresPlantilla {
  const e: ErroresPlantilla = {};
  const destinos = partirCorreos(p.destinatarios);
  if (destinos.length === 0) e.destinatarios = "Escribe al menos un destinatario.";
  else if (destinos.some((c) => !CORREO.test(c))) e.destinatarios = "Hay un correo con formato inválido.";
  if (partirCorreos(p.cc).some((c) => !CORREO.test(c))) e.cc = "Hay un correo con formato inválido.";
  if (!p.asunto.trim()) e.asunto = "Escribe el asunto.";
  if (!p.cuerpo.trim()) e.cuerpo = "Escribe el cuerpo del aviso.";
  for (const campo of ["asunto", "cuerpo"] as const) {
    const malas = variablesDesconocidas(p[campo]);
    if (malas.length > 0 && !e[campo]) {
      e[campo] = `Usaste un dato que no existe (${malas.join(", ")}). Usa los botones de datos para insertarlo.`;
    }
  }
  return e;
}
