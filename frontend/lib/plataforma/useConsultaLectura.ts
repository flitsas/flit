"use client";

// HU #15266 — consulta de solo lectura con sus estados (cargando, error con reintento, datos).
import { useCallback, useEffect, useState } from "react";

export function useConsultaLectura<T>(consulta: (signal: AbortSignal) => Promise<T>) {
  const [estado, setEstado] = useState<{ cargando: boolean; error: boolean; datos: T | null }>({
    cargando: true,
    error: false,
    datos: null,
  });
  const [intento, setIntento] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga vía API con AbortController
    setEstado({ cargando: true, error: false, datos: null });
    consulta(controller.signal).then(
      (datos) => {
        if (!controller.signal.aborted) setEstado({ cargando: false, error: false, datos });
      },
      () => {
        if (!controller.signal.aborted) setEstado({ cargando: false, error: true, datos: null });
      },
    );
    return () => controller.abort();
  }, [consulta, intento]);

  const reintentar = useCallback(() => setIntento((n) => n + 1), []);
  return { ...estado, reintentar };
}
