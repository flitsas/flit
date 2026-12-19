/**
 * Un campo de teléfono del directorio trae a veces varios números con su rótulo («195; WhatsApp +57 312 219 5227;
 * conmutador (604) 590 3317»). Cada número sale como su propio enlace, con solo sus cifras y sin la extensión.
 */
export type Telefono = { texto: string; numero: string };

export function telefonos(campo: string): Telefono[] {
  return campo
    .split(/;|,|\s+y\s+(?=[(+\d])/)
    .map(parte => parte.trim())
    .filter(Boolean)
    .map(texto => {
      // La extensión no se marca: el enlace llama al número y la extensión queda a la vista en el texto.
      const sinExtension = texto.split(/\b(?:ext|extensi[oó]n)\b/i)[0];
      const encontrado = sinExtension.match(/\+?[\d(][\d()\s.-]*\d/);
      const numero = encontrado ? encontrado[0].replace(/[^\d+]/g, "") : "";
      return { texto, numero: numero.replace(/(?!^)\+/g, "") };
    });
}

/**
 * Enlace para llamar. Si el texto trae extensión («ext. 12», «extensión 1013»), va después de una pausa («,»): el
 * teléfono marca el número, espera a que contesten y marca la extensión. Así la extensión no se pierde al llamar.
 */
export function enlaceTelefono(telefono: Telefono): string {
  const extension = /\b(?:ext|extensi[oó]n)\b\.?\s*:?\s*(\d{1,6})/i.exec(telefono.texto)?.[1];
  return `tel:${telefono.numero}${extension ? `,${extension}` : ""}`;
}
