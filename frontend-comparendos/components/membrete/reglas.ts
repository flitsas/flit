// DP 2.0 (S3.4): lo que la pantalla del membrete revisa antes de llamar a la API. La API vuelve a revisar todo (ServicioMembrete.cs,
// ImagenMembrete.cs); aquí solo se evita esperar por algo que ya se sabe que no sirve.
import { ApiError } from "@/lib/api";
import type { DatosMembrete, Membrete, PiezaMembrete } from "@/lib/membrete";

export const MARGEN_MINIMO = 5;
export const MARGEN_MAXIMO = 70;
/** Los márgenes de una hoja completa cuando la empresa no escribe los suyos (MembretePdf.cs). */
export const MARGEN_SUPERIOR_USUAL = 40;
export const MARGEN_INFERIOR_USUAL = 42;
export const MAXIMO_TEXTO_DOCUMENTO = 300;
export const MAXIMO_TEXTO_CORREO = 500;
const MAXIMO_BYTES = 400 * 1024;

export interface PiezaPantalla {
  titulo: string;
  ayuda: string;
}

export const PIEZAS: Record<PiezaMembrete, PiezaPantalla> = {
  encabezado: { titulo: "Encabezado", ayuda: "Para que llegue de borde a borde, 2550 por 300 píxeles. Un logo más corto queda a la izquierda, dentro de los márgenes." },
  pie: { titulo: "Pie de página", ayuda: "Las mismas medidas del encabezado. Un logo más corto queda centrado." },
  fondo: { titulo: "Página completa", ayuda: "Una hoja carta vertical, por ejemplo de 1700 por 2200 píxeles. Va detrás del texto en todas las páginas." },
  "encabezado-correo": { titulo: "Encabezado del correo", ayuda: "Para que llegue de borde a borde, 1280 por 240 píxeles. Un logo queda centrado, sin agrandarse. Sin imagen, sale el nombre de la empresa sobre su color." },
  "pie-correo": { titulo: "Pie del correo", ayuda: "Por ejemplo, 1280 por 120 píxeles. Es opcional." },
};

/** Los campos como se escriben: un número a medio escribir no puede borrarse solo. */
export interface FormMembrete {
  margenSuperiorMm: string;
  margenInferiorMm: string;
  textoPieDocumento: string;
  colorCorreo: string;
  textoPieCorreo: string;
}

export const aForm = (m: Membrete): FormMembrete => ({
  margenSuperiorMm: m.margenSuperiorMm?.toString() ?? "",
  margenInferiorMm: m.margenInferiorMm?.toString() ?? "",
  textoPieDocumento: m.textoPieDocumento ?? "",
  colorCorreo: m.colorCorreo ?? "",
  textoPieCorreo: m.textoPieCorreo ?? "",
});

const texto = (v: string) => v.replace(/\s+/g, " ").trim() || null;
const numero = (v: string) => (v.trim() ? Number(v) : null);

/** Lo que se manda: igual a como lo guarda la API, para comparar sin diferencias falsas. */
export const aDatos = (f: FormMembrete): DatosMembrete => ({
  margenSuperiorMm: numero(f.margenSuperiorMm),
  margenInferiorMm: numero(f.margenInferiorMm),
  textoPieDocumento: texto(f.textoPieDocumento),
  colorCorreo: colorCompleto(f.colorCorreo),
  textoPieCorreo: texto(f.textoPieCorreo),
});

/** «1a5fb4» también vale: el numeral se olvida al copiar el color de otra parte. */
function colorCompleto(v: string): string | null {
  const c = v.trim().toUpperCase();
  return c === "" ? null : /^[0-9A-F]{6}$/.test(c) ? `#${c}` : c;
}

/** Un margen que no es un número también es un cambio: en JSON se vería igual que vacío. */
const comparable = (f: FormMembrete) => JSON.stringify(aDatos(f), (_, v: unknown) => (Number.isNaN(v) ? "no es un número" : v));

export const haCambiado = (f: FormMembrete, m: Membrete): boolean => comparable(f) !== comparable(aForm(m));

export function erroresDe(f: FormMembrete): Partial<Record<keyof FormMembrete, string>> {
  const d = aDatos(f);
  const margen = (v: number | null) =>
    v !== null && !(Number.isInteger(v) && v >= MARGEN_MINIMO && v <= MARGEN_MAXIMO) ? `Escribe un número entero de ${MARGEN_MINIMO} a ${MARGEN_MAXIMO}.` : undefined;
  const errores = {
    margenSuperiorMm: margen(d.margenSuperiorMm),
    margenInferiorMm: margen(d.margenInferiorMm),
    colorCorreo: d.colorCorreo !== null && !/^#[0-9A-F]{6}$/.test(d.colorCorreo) ? "Escribe el color así: #1A5FB4." : undefined,
  };
  return Object.fromEntries(Object.entries(errores).filter(([, v]) => v));
}

export const imagenDe = (m: Membrete, pieza: PiezaMembrete) => m.imagenes.find((i) => i.pieza === pieza);

/** La misma regla de la API (MEMBRETE_VACIO): sin nada propio no hay qué publicar. */
export function estaVacio(m: Membrete, f: FormMembrete): boolean {
  const d = aDatos(f);
  return m.imagenes.length === 0 && !d.textoPieDocumento && !d.colorCorreo && !d.textoPieCorreo;
}

/** Cambia cuando cambia algo que se ve: decide cuándo volver a pedir la vista previa. */
export const claveDe = (m: Membrete): string => JSON.stringify([m.id, m.imagenes.map((i) => i.archivoId), aForm(m)]);

/** Vacío = se puede cargar. Las medidas las revisa la API, que abre la imagen. */
export function revisarImagen(archivo: File): string | null {
  if (!/\.(png|jpe?g)$/i.test(archivo.name)) return "La imagen debe ser PNG o JPG.";
  if (archivo.size === 0) return "El archivo está vacío.";
  if (archivo.size > MAXIMO_BYTES) return `La imagen pesa ${Math.ceil(archivo.size / 1024)} KB y el máximo es 400 KB. Redúcela y vuelve a cargarla.`;
  return null;
}

/** Un borrador que no se descartó porque ya no es el que se veía; null si falló por otra cosa. La pantalla se recarga sola: no se pide actualizar. */
export function noSeDescarto(e: unknown, uso: "aprobó" | "publicó"): string | null {
  if (!(e instanceof ApiError) || e.status !== 409) return null;
  return e.code === "SIN_BORRADOR"
    ? `El borrador ya no estaba: otra persona lo ${uso} o lo descartó. Esto es lo último.`
    : "No se descartó: otra persona cambió el borrador mientras lo tenías abierto. Esto es lo último; revísalo antes de descartarlo.";
}

/** Lo que respondió FLIT. Sin respuesta, el navegador da un mensaje en inglés que no ayuda. */
export const mensajeDe = (e: unknown): string =>
  e instanceof ApiError ? e.message : "Se perdió la conexión. Actualiza la página para ver en qué quedó y vuelve a intentar.";
