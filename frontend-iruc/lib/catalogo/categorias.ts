/**
 * Categoría tal como la guarda el catálogo. Si lo escrito coincide con una categoría existente sin importar
 * mayúsculas ni espacios sobrantes, se usa la existente; así «consulta vehicular» no crea un duplicado de
 * «Consulta vehicular». Si es nueva, se guarda limpia.
 */
export function categoriaCanonica(escrita: string, existentes: readonly string[]): string {
  const limpia = escrita.trim().replace(/\s+/g, " ");
  if (limpia === "") return "";
  const minusculas = limpia.toLocaleLowerCase("es");
  return existentes.find((c) => c.toLocaleLowerCase("es") === minusculas) ?? limpia;
}
