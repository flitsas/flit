"use client";

import { useEffect, useRef, type ReactNode } from "react";

/**
 * Lo que responde a un clic del pie de un diálogo y sale al final del contenido: con el diálogo lleno quedaba por debajo de lo
 * que se ve y parecía que el botón no había hecho nada. `vez` cambia en cada intento, para volver a mostrarlo.
 */
export function AvisoVisible({ vez = 0, children }: { vez?: number; children: ReactNode }) {
  const ref = useRef<HTMLDivElement>(null);
  useEffect(() => {
    ref.current?.scrollIntoView?.({ block: "nearest" });
  }, [vez]);
  return (
    <div ref={ref} className="scroll-mb-2">
      {children}
    </div>
  );
}
