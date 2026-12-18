"use client";

// HU #14829 — registro mínimo de «fuentes de trabajo sin guardar». Cada formulario que ya sabe si está sucio
// (el tracker de captura del wizard, o el `dirty` de un editor de Administración) registra aquí una función
// que responde «¿hay cambios sin guardar?». El SessionExpiredListener la consulta en el instante del corte por
// permiso, antes de redirigir. No guarda datos ni retrasa el corte: solo responde sí/no.
import { useEffect, useRef } from "react";

type UnsavedSource = () => boolean;

const sources = new Set<UnsavedSource>();

/** Registra una fuente; devuelve la función que la retira. */
export function registerUnsavedWorkSource(source: UnsavedSource): () => void {
  sources.add(source);
  return () => {
    sources.delete(source);
  };
}

/** ¿Alguna fuente registrada reporta cambios sin guardar? Un fallo de una fuente se ignora (cuenta como limpia). */
export function hasUnsavedWork(): boolean {
  for (const source of sources) {
    try {
      if (source()) return true;
    } catch {
      // una fuente defectuosa no debe romper el corte
    }
  }
  return false;
}

/** Registra mientras el componente esté montado; `isDirty` se lee en el momento de consultar (siempre el último valor). */
export function useUnsavedWorkSource(isDirty: UnsavedSource): void {
  const ref = useRef(isDirty);
  useEffect(() => {
    ref.current = isDirty;
  });
  useEffect(() => registerUnsavedWorkSource(() => ref.current()), []);
}
