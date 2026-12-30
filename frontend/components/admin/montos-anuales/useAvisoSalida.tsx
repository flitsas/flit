"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import { useRouter } from "next/navigation";
import { useUnsavedWorkSource } from "@/lib/auth/unsaved-work";
import { SalirSinGuardarModal } from "./SalirSinGuardarModal";

/** Enlace que saca de la ruta actual en esta misma pestaña, o `null`. */
function enlaceDeSalida(e: MouseEvent): HTMLAnchorElement | null {
  if (e.defaultPrevented || e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return null;
  const enlace = e.target instanceof Element ? e.target.closest<HTMLAnchorElement>("a[href]") : null;
  if (!enlace || (enlace.target && enlace.target !== "_self") || enlace.hasAttribute("download")) return null;
  // Hacia otro origen se descarga la página: de eso se ocupa `beforeunload`.
  return enlace.origin === window.location.origin && enlace.pathname !== window.location.pathname ? enlace : null;
}

/**
 * Pregunta antes de salir con cambios sin guardar o mientras se guardan (spec #15299 §3.6). Cubre la recarga, los enlaces
 * y el corte de sesión; los botones que navegan pasan su acción por `pedirSalida`. El botón Atrás no se puede detener.
 */
export function useAvisoSalida({ pendientes, guardando }: { pendientes: number; guardando: boolean }) {
  const router = useRouter();
  const activo = guardando || pendientes > 0;
  const [salida, setSalida] = useState<{ accion: () => void } | null>(null);
  /** El usuario ya aceptó salir: la navegación en curso no vuelve a preguntar. */
  const aceptadaRef = useRef(false);

  // Si el guardado termina bien con el aviso abierto, ya no hay nada que perder y el usuario se queda.
  if (salida && !activo) setSalida(null);

  useUnsavedWorkSource(() => activo);

  useEffect(() => {
    aceptadaRef.current = false;
    if (!activo) return;
    const alDescargar = (e: BeforeUnloadEvent) => {
      if (!aceptadaRef.current) e.preventDefault();
    };
    // Captura en `document`: corre antes que el `onClick` de `next/link`.
    const alPulsar = (e: MouseEvent) => {
      const enlace = aceptadaRef.current ? null : enlaceDeSalida(e);
      if (!enlace) return;
      e.preventDefault();
      e.stopPropagation();
      const destino = `${enlace.pathname}${enlace.search}${enlace.hash}`;
      // Se repite el mismo clic para conservar cómo navega cada enlace; si su menú ya se cerró, se va a la ruta.
      setSalida({ accion: () => (enlace.isConnected ? enlace.click() : router.push(destino)) });
    };
    window.addEventListener("beforeunload", alDescargar);
    document.addEventListener("click", alPulsar, true);
    return () => {
      window.removeEventListener("beforeunload", alDescargar);
      document.removeEventListener("click", alPulsar, true);
    };
  }, [activo, router]);

  const pedirSalida = useCallback(
    (accion: () => void) => {
      if (activo) setSalida({ accion });
      else accion();
    },
    [activo],
  );

  const modal =
    salida && activo ? (
      <SalirSinGuardarModal
        motivo={{ tipo: guardando ? "guardando" : "salir" }}
        cambios={pendientes}
        onSeguir={() => setSalida(null)}
        onDescartar={() => {
          aceptadaRef.current = true;
          setSalida(null);
          salida.accion();
        }}
      />
    ) : null;

  return { pedirSalida, modal };
}
