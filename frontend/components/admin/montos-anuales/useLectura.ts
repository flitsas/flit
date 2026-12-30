"use client";

import { useCallback, useEffect, useRef, useState } from "react";

interface EstadoLectura {
  /** Ya llegaron datos al menos una vez: lo que falle después no desmonta la pantalla. */
  leido: boolean;
  error: unknown;
  /** Recarga pedida por el usuario, en curso. */
  recargando: boolean;
  /** La lectura que falló la pidió el usuario. */
  falloPedido: boolean;
}

/**
 * Lectura cancelable con un solo canal: una petición nueva cancela la anterior, así una respuesta vieja nunca pisa a una
 * nueva. Entrega los datos por `onDatos`; `pedir` y `onDatos` deben ser estables. Al cambiar `version` relee sin cargador.
 */
export function useLectura<D>(
  pedir: (signal: AbortSignal) => Promise<D>,
  onDatos: (datos: D, pedida: boolean) => void,
  version = 0,
) {
  const [estado, setEstado] = useState<EstadoLectura>({ leido: false, error: null, recargando: false, falloPedido: false });
  const [intento, setIntento] = useState(0);
  const controlRef = useRef<AbortController | null>(null);
  const pedidaRef = useRef(false);

  useEffect(() => {
    const control = new AbortController();
    controlRef.current = control;
    const terminar = () => {
      controlRef.current = null;
      const pedida = pedidaRef.current;
      pedidaRef.current = false;
      return pedida;
    };
    pedir(control.signal).then(
      (datos) => {
        if (control.signal.aborted) return;
        onDatos(datos, terminar());
        setEstado({ leido: true, error: null, recargando: false, falloPedido: false });
      },
      (error: unknown) => {
        if (control.signal.aborted) return;
        const falloPedido = terminar();
        setEstado((e) => ({ ...e, error, recargando: false, falloPedido }));
      },
    );
    return () => control.abort();
  }, [pedir, onDatos, intento, version]);

  /** `pedida`: la pidió el usuario sobre datos que ya se ven; el aviso anterior sigue hasta que termine. */
  const recargar = useCallback((pedida = false) => {
    if (pedida) pedidaRef.current = true;
    setEstado((e) => (pedida ? { ...e, recargando: true } : { ...e, error: null }));
    setIntento((n) => n + 1);
  }, []);

  const { error } = estado;
  /** Cancela la lectura en curso antes de escribir. Devuelve si los datos quedan sin poner al día, para volver a leer si falla. */
  const interrumpir = useCallback((): boolean => {
    const atrasados = controlRef.current !== null || error !== null;
    controlRef.current?.abort();
    controlRef.current = null;
    setEstado((e) => (e.error === null ? e : { ...e, error: null }));
    return atrasados;
  }, [error]);

  const status = estado.leido ? ("ready" as const) : estado.error ? ("error" as const) : ("loading" as const);
  return { ...estado, status, recargar, interrumpir };
}
