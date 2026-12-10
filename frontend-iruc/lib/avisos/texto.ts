/**
 * El backend guarda el cuerpo del aviso como HTML. El usuario escribe texto simple: estas funciones convierten en ambos
 * sentidos sin que el usuario vea etiquetas. Los datos `{{variable}}` no cambian al convertir.
 */
const ENTIDADES: Record<string, string> = { "&amp;": "&", "&lt;": "<", "&gt;": ">", "&quot;": '"', "&#39;": "'", "&nbsp;": " " };

/** HTML guardado → texto simple: un párrafo por línea, sin etiquetas. */
export function htmlATexto(html: string): string {
  return html
    .replace(/<br\s*\/?>/gi, "\n")
    .replace(/<\/p>\s*/gi, "\n\n")
    .replace(/<[^>]+>/g, "")
    .replace(/&(amp|lt|gt|quot|#39|nbsp);/g, (m) => ENTIDADES[m] ?? m)
    .replace(/\n{3,}/g, "\n\n")
    .trim();
}

/** Texto simple → HTML: se escapa lo que escribió el usuario y cada párrafo va en su `<p>`. */
export function textoAHtml(texto: string): string {
  return texto
    .split(/\n\s*\n|\n/)
    .map((l) => l.trim())
    .filter(Boolean)
    .map((l) => `<p>${l.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;").replace(/'/g, "&#39;")}</p>`)
    .join("");
}

/** Párrafos de un texto simple, para la vista previa. */
export function parrafos(texto: string): string[] {
  return texto
    .split(/\n\s*\n|\n/)
    .map((l) => l.trim())
    .filter(Boolean);
}
