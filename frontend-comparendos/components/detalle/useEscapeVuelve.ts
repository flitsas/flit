"use client";

import { useEffect } from "react";
import { useRouter } from "next/navigation";
import { escapeVuelve, hayCapaAbierta } from "@/components/detalle/ruta";

/** En una ficha (comparendo, carta), Escape vuelve a la pantalla de origen. */
export function useEscapeVuelve(volver: string) {
  const router = useRouter();
  useEffect(() => {
    // Escape cierra solo la capa de arriba. Si había una (modal, menú, dock), la página se queda: se mide en la CAPTURA,
    // porque al burbujear la capa ya pudo desmontarse (React 19 aplica el cierre entre un listener y otro).
    let habiaCapa = false;
    const alCapturar = (e: KeyboardEvent) => {
      if (e.key === "Escape") habiaCapa = hayCapaAbierta(document);
    };
    const alPulsar = (e: KeyboardEvent) => {
      if (escapeVuelve(e, habiaCapa)) router.push(volver);
      habiaCapa = false;
    };
    window.addEventListener("keydown", alCapturar, true);
    window.addEventListener("keydown", alPulsar);
    return () => {
      window.removeEventListener("keydown", alCapturar, true);
      window.removeEventListener("keydown", alPulsar);
    };
  }, [router, volver]);
}
