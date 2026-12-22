"use client";

import { useEffect, useState } from "react";
import type { UiStatus } from "@flit/ui/UiStateBoundary";
import { ApiError } from "@/lib/api";

/**
 * Carga independiente de un bloque del Inicio: si falla, solo ese bloque muestra el error (con reintento) y los demás
 * siguen. `habilitado` en falso no llama a nada (carga perezosa por pestaña); una vez cargado el dato se conserva
 * aunque la persona cambie de pestaña. `cargar` debe tener identidad estable (useCallback o función de módulo).
 */
export function useBloque<T>(cargar: () => Promise<T>, clave: string, habilitado: boolean) {
  const [intento, setIntento] = useState(0);
  const llave = `${clave}|${intento}`;
  const [res, setRes] = useState<{ llave: string; datos: T | null; prohibido?: boolean } | null>(null);

  useEffect(() => {
    if (!habilitado) return;
    let vigente = true;
    cargar()
      .then((datos) => vigente && setRes({ llave, datos }))
      .catch((e: unknown) => vigente && setRes({ llave, datos: null, prohibido: e instanceof ApiError && e.status === 403 }));
    return () => {
      vigente = false;
    };
  }, [cargar, llave, habilitado]);

  const actual = res?.llave === llave ? res : null;
  const status: UiStatus = !actual ? "loading" : actual.datos === null ? "error" : "ready";
  return {
    status,
    datos: actual?.datos ?? null,
    prohibido: Boolean(actual?.prohibido),
    reintentar: () => setIntento((n) => n + 1),
  };
}
