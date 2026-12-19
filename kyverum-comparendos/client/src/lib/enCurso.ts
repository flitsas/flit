import { useCallback, useState } from "react";

/**
 * Acciones en curso por fila. Una acción sobre una fila (actualizar, quitar, aprobar) solo bloquea esa fila: las demás
 * siguen disponibles. Se engancha en las opciones de la mutación (`onMutate` y `onSettled`), que corren en cada llamada
 * aunque haya varias a la vez, y `clave` dice qué filas toca cada llamada (una o varias, en las acciones en lote).
 */
export function useEnCurso<V>(clave: (variables: V) => string | number | ReadonlyArray<string | number>) {
  const [enCurso, setEnCurso] = useState<ReadonlySet<string>>(() => new Set());
  const claves = useCallback((variables: V) => { const k = clave(variables); return (Array.isArray(k) ? k : [k]).map(String); }, [clave]);
  const empezar = useCallback((variables: V) => setEnCurso(actual => new Set([...actual, ...claves(variables)])), [claves]);
  const terminar = useCallback((_data: unknown, _error: unknown, variables: V) => setEnCurso(actual => {
    const siguiente = new Set(actual);
    for (const k of claves(variables)) siguiente.delete(k);
    return siguiente;
  }), [claves]);
  const esta = useCallback((fila: string | number) => enCurso.has(String(fila)), [enCurso]);
  return { esta, empezar, terminar, alguna: enCurso.size > 0 };
}
