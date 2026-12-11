/**
 * HU #14910 — «Cambio masivo a entregado»: validación en cliente del lote que arma FLITO.
 *
 * Función pura: el servidor vuelve a validar todo; esto solo da la respuesta inmediata en el paso 1 y
 * deja el botón «Ver vista previa» deshabilitado mientras la cabecera no sea correcta.
 *
 * Formato:
 *   LOTE <clave> · destino=entregado · n=<N>
 *   <Guid>\t<radicado>      (una línea por trámite)
 */
export type ErrorLoteCodigo =
  | 'vacio'
  | 'cabecera_invalida'
  | 'destino_invalido'
  | 'conteo_no_coincide'
  | 'linea_invalida';

export interface ErrorLote {
  codigo: ErrorLoteCodigo;
  mensaje: string;
  /** Número de línea del texto (1 = cabecera) cuando el error es de una línea concreta. */
  linea?: number;
}

export interface LineaLote {
  /** Número de línea en el texto pegado (la cabecera es la 1). */
  linea: number;
  procedureInstanceId: string;
  radicado: string;
}

export type ResultadoParseoLote =
  | { ok: true; clave: string; destino: string; declarados: number; lineas: LineaLote[] }
  | { ok: false; error: ErrorLote };

const GUID_RE = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const CABECERA_RE = /^LOTE\s+(\S+)\s*[·|]\s*destino=(\S+)\s*[·|]\s*n=(\d+)\s*$/i;
export const DESTINO_LOTE = 'entregado';

const fallo = (codigo: ErrorLoteCodigo, mensaje: string, linea?: number): ResultadoParseoLote => ({
  ok: false,
  error: { codigo, mensaje, linea },
});

export function parsearLote(texto: string): ResultadoParseoLote {
  const todas = texto.split(/\r\n|\n|\r/);
  // Se toleran líneas vacías al final (y al inicio): nunca cuentan como línea de datos.
  while (todas.length > 0 && todas[todas.length - 1].trim() === '') todas.pop();
  let inicio = 0;
  while (inicio < todas.length && todas[inicio].trim() === '') inicio++;
  if (inicio >= todas.length) {
    return fallo('vacio', 'Pega el lote que armó FLITO: la primera línea es la cabecera.');
  }

  const m = CABECERA_RE.exec(todas[inicio].trim());
  if (!m) {
    return fallo(
      'cabecera_invalida',
      'La cabecera no es válida. Debe ser: LOTE <clave> · destino=entregado · n=<cantidad>.',
      inicio + 1,
    );
  }
  const [, clave, destino, n] = m;
  if (destino.toLowerCase() !== DESTINO_LOTE) {
    return fallo('destino_invalido', `El destino «${destino}» no es válido: este lote solo puede ir a «entregado».`, inicio + 1);
  }
  const declarados = Number(n);

  const lineas: LineaLote[] = [];
  for (let i = inicio + 1; i < todas.length; i++) {
    const cruda = todas[i];
    if (cruda.trim() === '') continue;
    const partes = cruda.split('\t');
    const id = partes[0]?.trim() ?? '';
    const radicado = partes.slice(1).join('\t').trim();
    if (partes.length < 2 || !GUID_RE.test(id) || radicado === '') {
      return fallo(
        'linea_invalida',
        `La línea ${i + 1} no es válida: se espera «<identificador>⇥<radicado>» separados por tabulador.`,
        i + 1,
      );
    }
    lineas.push({ linea: i + 1, procedureInstanceId: id, radicado });
  }

  if (lineas.length !== declarados) {
    return fallo(
      'conteo_no_coincide',
      `La cabecera declara ${declarados} ${declarados === 1 ? 'línea' : 'líneas'} pero el texto trae ${lineas.length}.`,
    );
  }
  return { ok: true, clave, destino: DESTINO_LOTE, declarados, lineas };
}

/** Resumen de la cabecera correcta (copy del diseño). */
export function resumenCabecera(r: Extract<ResultadoParseoLote, { ok: true }>): string {
  return `Cabecera correcta · Lote ${r.clave} · destino ${r.destino} · ${r.lineas.length} líneas de ${r.declarados} declaradas`;
}

/** Identificador abreviado para la tabla: primeros 8 caracteres del Guid. */
export function abreviarId(id: string): string {
  return id.length > 8 ? `${id.slice(0, 8)}…` : id;
}
