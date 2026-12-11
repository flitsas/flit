"use client";

import { useEffect, useRef, useState, useSyncExternalStore } from "react";

function suscribirVisibilidad(aviso: () => void): () => void {
  document.addEventListener("visibilitychange", aviso);
  return () => document.removeEventListener("visibilitychange", aviso);
}

export interface EstadoEnVivo<T> {
  estado: "cargando" | "error" | "listo";
  datos: T | null;
  /** Segundos desde la última lectura exitosa (se actualiza cada segundo mientras la pestaña está visible). */
  segundos: number;
  /** La pestaña está oculta: no se consulta ni se cuenta. */
  pausado: boolean;
}

/**
 * Lectura periódica «en vivo». Se pausa mientras la pestaña está oculta (visibilitychange) y al volver a verse
 * consulta de inmediato. `clave` identifica la consulta vigente: al cambiar, la vista vuelve a «cargando».
 */
export function useEnVivo<T>(cargar: () => Promise<T>, clave: string, intervaloMs = 10_000): EstadoEnVivo<T> & { reintentar: () => void } {
  const cargarRef = useRef(cargar);
  useEffect(() => {
    cargarRef.current = cargar;
  });
  const [lectura, setLectura] = useState<{ clave: string; datos: T | null; en: number } | null>(null);
  const [ahora, setAhora] = useState(0);
  const pausado = useSyncExternalStore(suscribirVisibilidad, () => document.hidden, () => false);
  const [intento, setIntento] = useState(0);

  useEffect(() => {
    let vigente = true;
    let temporizador: ReturnType<typeof setInterval> | null = null;
    let reloj: ReturnType<typeof setInterval> | null = null;

    const leer = () => {
      cargarRef
        .current()
        .then((d) => {
          if (!vigente) return;
          const t = Date.now();
          setLectura({ clave, datos: d, en: t });
          setAhora(t);
        })
        .catch(() => vigente && setLectura((l) => (l && l.clave === clave && l.datos !== null ? l : { clave, datos: null, en: 0 })));
    };
    const detener = () => {
      if (temporizador) clearInterval(temporizador);
      if (reloj) clearInterval(reloj);
      temporizador = null;
      reloj = null;
    };
    const iniciar = () => {
      detener();
      leer();
      temporizador = setInterval(leer, intervaloMs);
      reloj = setInterval(() => setAhora(Date.now()), 1000);
    };
    const alCambiarVisibilidad = () => {
      if (document.hidden) detener();
      else iniciar();
    };

    if (!document.hidden) iniciar();
    document.addEventListener("visibilitychange", alCambiarVisibilidad);
    return () => {
      vigente = false;
      detener();
      document.removeEventListener("visibilitychange", alCambiarVisibilidad);
    };
  }, [clave, intervaloMs, intento]);

  const actual = lectura?.clave === clave ? lectura : null;
  const estado = !actual ? "cargando" : actual.datos === null ? "error" : "listo";
  const segundos = actual && actual.datos !== null && ahora > 0 ? Math.max(0, Math.floor((ahora - actual.en) / 1000)) : 0;
  return { estado, datos: actual?.datos ?? null, segundos, pausado, reintentar: () => setIntento((n) => n + 1) };
}
