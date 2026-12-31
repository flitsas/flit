/**
 * Las descripciones del catálogo de infracciones traen oraciones que empiezan en minúscula («ordenado por la Ley.
 * además, el vehículo será inmovilizado»). Se muestran con mayúscula inicial en cada oración.
 */
export function oraciones(texto: string | null): string | null {
  if (texto === null) return null;
  return texto.trim().replace(/(^|[.!?]\s+)(\p{Ll})/gu, (_todo, antes: string, letra: string) => `${antes}${letra.toUpperCase()}`);
}
