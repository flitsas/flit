// Columnas configurables de la bandeja (spec §7.1, matriz T2): cada usuario oculta las que no usa y se recuerdan en
// este navegador. Se guardan las OCULTAS y las columnas que existían al guardar: una columna nueva aparece visible, salvo
// las que vienen ocultas por defecto. El número del comparendo nunca se oculta (es la fila). Lo visible es también lo
// que trae el Excel (HU #13871).

export const COLUMNA_FIJA = "numero";

/** Versión 2 (Frente 7): «Ventana de descuento» y «Fin del descuento» pasan a verse por defecto. */
export const claveColumnas = (usuarioId: string) => `gdc.bandeja.columnasOcultas.v2.${usuarioId}`;
/** La clave anterior: solo se lee, una vez, para migrar lo guardado. */
export const claveColumnasV1 = (usuarioId: string) => `gdc.bandeja.columnasOcultas.${usuarioId}`;

/** Las columnas que dejaron de venir ocultas en la versión 2: quien las ocultó con la versión 1 no lo decidió él. */
const VISIBLES_DESDE_V2 = ["ventana", "finDescuento"];

/**
 * Migración de una sola vez: de lo guardado con la clave v1 quita «ventana» y «finDescuento» de las ocultas, para que
 * quien nunca las vio (venían ocultas de fábrica) las vea. Lo demás que ocultó se respeta. Devuelve null si no hay nada
 * que migrar (sin texto o dañado).
 */
export function migrarOcultasV1(texto: string | null | undefined): string | null {
  if (!texto) return null;
  try {
    const v: unknown = JSON.parse(texto);
    const sinVisibles = (lista: unknown[]) => lista.filter((x) => !(typeof x === "string" && VISIBLES_DESDE_V2.includes(x)));
    if (Array.isArray(v)) return JSON.stringify({ ocultas: sinVisibles(v), conocidas: [] });
    if (v && typeof v === "object" && Array.isArray((v as { ocultas?: unknown }).ocultas)) {
      const obj = v as { ocultas: unknown[]; conocidas?: unknown };
      return JSON.stringify({ ocultas: sinVisibles(obj.ocultas), conocidas: Array.isArray(obj.conocidas) ? obj.conocidas : [] });
    }
    return null;
  } catch {
    return null;
  }
}

/** HU #13871: las columnas que antes solo estaban en el Excel; existen en la tabla, pero vienen ocultas. */
export const OCULTAS_POR_DEFECTO = ["activo", "cobroCoactivo", "siguientePaso"];

/**
 * Interpreta lo guardado: solo claves que existen y nunca la fija. Una columna de `porDefecto` queda oculta mientras el
 * usuario no la haya visto al guardar (las listas viejas, de antes de que existieran, no la conocían). Sin nada guardado
 * o con algo dañado: solo las ocultas por defecto.
 */
export function leerOcultas(texto: string | null | undefined, validas: readonly string[], porDefecto: readonly string[] = []): string[] {
  const limpiar = (v: unknown[]) => v.filter((x): x is string => typeof x === "string" && x !== COLUMNA_FIJA && validas.includes(x));
  const nuevas = (conocidas: string[]) => porDefecto.filter((k) => validas.includes(k) && !conocidas.includes(k));
  if (!texto) return nuevas([]);
  try {
    const v: unknown = JSON.parse(texto);
    if (Array.isArray(v)) return [...new Set([...limpiar(v), ...nuevas([])])];
    if (v && typeof v === "object" && Array.isArray((v as { ocultas?: unknown }).ocultas)) {
      const { ocultas, conocidas } = v as { ocultas: unknown[]; conocidas?: unknown };
      return [...new Set([...limpiar(ocultas), ...nuevas(Array.isArray(conocidas) ? limpiar(conocidas) : [])])];
    }
    return nuevas([]);
  } catch {
    return nuevas([]);
  }
}

/** De las claves que el usuario dejó visibles, las que quedan ocultas. */
export const ocultasDesde = (visibles: readonly string[], todas: readonly string[]) =>
  todas.filter((k) => k !== COLUMNA_FIJA && !visibles.includes(k));

export function guardadas(usuarioId: string, validas: readonly string[]): string[] {
  if (typeof window === "undefined") return leerOcultas(null, validas, OCULTAS_POR_DEFECTO);
  try {
    const actual = window.localStorage.getItem(claveColumnas(usuarioId));
    if (actual !== null) return leerOcultas(actual, validas, OCULTAS_POR_DEFECTO);
    // Primera lectura con la versión 2: se migra lo guardado con la 1 y se guarda ya migrado (no se vuelve a migrar).
    const migrado = migrarOcultasV1(window.localStorage.getItem(claveColumnasV1(usuarioId)));
    if (migrado === null) return leerOcultas(null, validas, OCULTAS_POR_DEFECTO);
    window.localStorage.setItem(claveColumnas(usuarioId), migrado);
    return leerOcultas(migrado, validas, OCULTAS_POR_DEFECTO);
  } catch {
    return leerOcultas(null, validas, OCULTAS_POR_DEFECTO);
  }
}

export function guardar(usuarioId: string, ocultas: readonly string[], conocidas: readonly string[]) {
  try {
    window.localStorage.setItem(claveColumnas(usuarioId), JSON.stringify({ ocultas, conocidas }));
  } catch {
    // Sin almacenamiento (modo privado): la preferencia dura lo que dure la pantalla.
  }
}
