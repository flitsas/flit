"use client";

import { useEffect } from "react";

/**
 * Mientras haya algo en curso se vuelve a consultar cada pocos segundos. Con la pestaña oculta no se pregunta: al volver a
 * ella se consulta de una vez. Quien lo usa pasa `activo` en falso mientras espera la respuesta, para que un pedido lento
 * alcance a terminar en vez de que el siguiente lo cancele.
 */
export function useSondeo(activo: boolean, recargar: () => void, ms = 4000) {
  useEffect(() => {
    if (!activo) return;
    const consultar = () => {
      if (document.visibilityState !== "hidden") recargar();
    };
    const t = setInterval(consultar, ms);
    document.addEventListener("visibilitychange", consultar);
    return () => {
      clearInterval(t);
      document.removeEventListener("visibilitychange", consultar);
    };
  }, [activo, recargar, ms]);
}
