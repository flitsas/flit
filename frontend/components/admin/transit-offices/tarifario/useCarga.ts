import { useCallback, useEffect, useState } from "react";
import { esAborto } from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import { esSinPermiso } from "@/lib/api/admin-ot-tarifario";

interface Carga<T> {
  status: "loading" | "error" | "ready";
  datos: T | null;
  /** Último fallo; se conserva mientras se reintenta. */
  error: unknown;
}

/** Lectura cancelable de un bloque. Al recargar conserva los datos anteriores en `datos`. */
export function useCarga<T>(
  pedir: (signal: AbortSignal) => Promise<T>,
  /** El servidor negó el permiso (403). Debe ser estable. */
  onSinAcceso?: () => void,
) {
  const [estado, setEstado] = useState<Carga<T>>({ status: "loading", datos: null, error: null });
  const [intento, setIntento] = useState(0);

  useEffect(() => {
    const control = new AbortController();
    pedir(control.signal).then(
      (datos) => {
        if (!control.signal.aborted) setEstado({ status: "ready", datos, error: null });
      },
      (err: unknown) => {
        if (control.signal.aborted || esAborto(err)) return;
        setEstado((e) => ({ ...e, status: "error", error: err }));
        if (esSinPermiso(err)) onSinAcceso?.();
      },
    );
    return () => control.abort();
  }, [pedir, intento, onSinAcceso]);

  const recargar = useCallback(() => {
    setEstado((e) => ({ ...e, status: "loading" }));
    setIntento((n) => n + 1);
  }, []);
  const reemplazar = useCallback((datos: T) => setEstado({ status: "ready", datos, error: null }), []);
  /** Cambia una parte de lo leído sin tocar el estado de la lectura. */
  const actualizar = useCallback(
    (cambiar: (datos: T) => T) => setEstado((e) => (e.datos === null ? e : { ...e, datos: cambiar(e.datos) })),
    [],
  );

  return { ...estado, recargar, reemplazar, actualizar };
}
