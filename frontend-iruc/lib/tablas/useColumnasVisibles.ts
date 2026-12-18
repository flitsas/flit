"use client";

import { useCallback, useMemo, useSyncExternalStore } from "react";
import { useUsuarioTablas } from "./UsuarioTablas";

/** Versión del esquema guardado; si cambia, lo guardado con otra versión se ignora y se usan las de por defecto. */
export const VERSION_COLUMNAS = 1;
const PREFIJO = `flit.iruc.columnas.v${VERSION_COLUMNAS}`;

interface Guardado {
  v: number;
  /** Columnas que la persona dejó visibles. */
  visibles: string[];
  /** Columnas que existían cuando guardó: las que no estén aquí son nuevas y se muestran. */
  conocidas: string[];
}

/** Clave de almacenamiento: producto, versión, usuario y tabla. */
export function claveColumnas(usuarioId: string, tabla: string): string {
  return `${PREFIJO}.${usuarioId || "anonimo"}.${tabla}`;
}

/**
 * Decide qué columnas se ven a partir de lo guardado y de las columnas disponibles hoy:
 * - las guardadas que ya no existen se ignoran;
 * - las columnas nuevas (que no existían al guardar) se muestran si están en `porDefecto`;
 * - si no queda ninguna, o lo guardado es inválido, se usan las de por defecto.
 * El resultado respeta el orden de `disponibles`.
 */
export function resolverColumnasVisibles(
  crudo: string | null,
  disponibles: readonly string[],
  porDefecto: readonly string[],
): string[] {
  const defecto = disponibles.filter((c) => porDefecto.includes(c));
  const base = defecto.length > 0 ? defecto : [...disponibles];
  if (!crudo) return base;
  let g: Guardado;
  try {
    const p: unknown = JSON.parse(crudo);
    const o = p as Partial<Guardado> | null;
    if (!o || o.v !== VERSION_COLUMNAS || !Array.isArray(o.visibles) || !Array.isArray(o.conocidas)) return base;
    g = { v: o.v, visibles: o.visibles.map(String), conocidas: o.conocidas.map(String) };
  } catch {
    return base;
  }
  const resultado = disponibles.filter((c) => (g.visibles.includes(c) ? true : !g.conocidas.includes(c) && porDefecto.includes(c)));
  return resultado.length > 0 ? resultado : base;
}

// Si el navegador bloquea el almacenamiento, la elección vive en memoria mientras dure la página.
const enMemoria = new Map<string, string>();
const suscriptores = new Set<() => void>();

/** Solo para pruebas: olvida lo guardado en memoria. */
export function olvidarColumnasEnMemoria(): void {
  enMemoria.clear();
}

function leer(clave: string): string | null {
  const memoria = enMemoria.get(clave);
  if (memoria !== undefined) return memoria;
  try {
    return localStorage.getItem(clave);
  } catch {
    return null;
  }
}

function escribir(clave: string, valor: string): void {
  try {
    localStorage.setItem(clave, valor);
    enMemoria.delete(clave);
  } catch {
    enMemoria.set(clave, valor);
  }
  suscriptores.forEach((f) => f());
}

function suscribir(aviso: () => void): () => void {
  suscriptores.add(aviso);
  const alAlmacen = (e: StorageEvent) => {
    if (!e.key || e.key.startsWith(PREFIJO)) aviso();
  };
  window.addEventListener("storage", alAlmacen);
  return () => {
    suscriptores.delete(aviso);
    window.removeEventListener("storage", alAlmacen);
  };
}

export interface ColumnasVisibles {
  /** Claves visibles, en el orden de las disponibles. Nunca queda vacío. */
  visibles: string[];
  /** Guarda la elección (se ignora si viene vacía: siempre queda al menos una columna). */
  setVisibles: (claves: readonly string[]) => void;
  esVisible: (clave: string) => boolean;
}

/**
 * Columnas visibles de una tabla, recordadas en este navegador por usuario y por tabla (localStorage; si falla,
 * se queda en memoria). `disponibles` son las claves que la tabla ofrece hoy; `porDefecto` las que se ven sin elección.
 * `onOcultar` recibe las columnas que acaban de ocultarse (para quitar su filtro y no dejar filtros invisibles).
 */
export function useColumnasVisibles(
  tabla: string,
  disponibles: readonly string[],
  porDefecto?: readonly string[],
  onOcultar?: (claves: string[]) => void,
): ColumnasVisibles {
  const usuario = useUsuarioTablas();
  const clave = claveColumnas(usuario, tabla);
  const cruda = useSyncExternalStore(
    suscribir,
    () => leer(clave),
    () => null,
  );
  const llaveDisp = disponibles.join("\u0000");
  const llaveDef = (porDefecto ?? disponibles).join("\u0000");
  const visibles = useMemo(
    () => resolverColumnasVisibles(cruda, disponibles, porDefecto ?? disponibles),
    // eslint-disable-next-line react-hooks/exhaustive-deps -- las llaves representan el contenido de los arreglos
    [cruda, llaveDisp, llaveDef],
  );

  const setVisibles = useCallback(
    (claves: readonly string[]) => {
      const nuevas = disponibles.filter((c) => claves.includes(c));
      if (nuevas.length === 0) return;
      const ocultas = visibles.filter((c) => !nuevas.includes(c));
      const g: Guardado = { v: VERSION_COLUMNAS, visibles: nuevas, conocidas: [...disponibles] };
      escribir(clave, JSON.stringify(g));
      if (ocultas.length > 0) onOcultar?.(ocultas);
    },
    // eslint-disable-next-line react-hooks/exhaustive-deps -- `disponibles` se compara por contenido (llaveDisp)
    [clave, llaveDisp, visibles, onOcultar],
  );

  const esVisible = useCallback((c: string) => visibles.includes(c), [visibles]);
  return { visibles, setVisibles, esVisible };
}
