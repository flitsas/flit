// Simula `next/navigation` como lo hace Next: `useSearchParams` NO lee `window.location` en cada render, solo cambia cuando
// la página navega con `router.replace`. Un simulacro que lee la URL directamente esconde el fallo de usar
// `window.history.replaceState` (la URL cambia, pero `useSearchParams` no se entera y el selector de empresa vuelve a «Todas»).
import { useSyncExternalStore } from "react";

let congelado: string | null = null;
const oyentes = new Set<() => void>();

/** Cada prueba empieza leyendo la URL que ella misma deje puesta antes de montar la página. */
export function reiniciarNavegacion() {
  congelado = null;
}

function suscribir(fn: () => void) {
  oyentes.add(fn);
  return () => oyentes.delete(fn);
}

function instantanea(): string {
  if (congelado === null) congelado = window.location.search;
  return congelado;
}

export function useSearchParams() {
  return new URLSearchParams(useSyncExternalStore(suscribir, instantanea, instantanea));
}

const router = {
  replace(destino: string) {
    window.history.replaceState(null, "", destino);
    congelado = window.location.search;
    oyentes.forEach((fn) => fn());
  },
  push(destino: string) {
    router.replace(destino);
  },
};

export function useRouter() {
  return router;
}
