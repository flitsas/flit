/**
 * Código del servicio a partir de su nombre: sin tildes, en mayúsculas y con guiones («Consulta de ficha» →
 * «CONSULTA-DE-FICHA»). El backend lo exige único; si ya existe, el alta responde 409 y el wizard lo muestra.
 */
export function codigoDesdeNombre(nombre: string): string {
  return nombre
    .normalize("NFD")
    .replace(/[\u0300-\u036f]/g, "")
    .toUpperCase()
    .replace(/[^A-Z0-9]+/g, "-")
    .replace(/^-+|-+$/g, "")
    .slice(0, 60);
}
