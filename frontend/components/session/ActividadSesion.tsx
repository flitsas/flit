"use client";

// Épica #14492, HU #14832 (ADR-0097 B1). Detecta actividad real (clic, teclado, cambio de ruta) y la convierte en
// latidos compartidos entre pestañas. No pinta nada. Solo Trámites/Administración: se omite en login, invitaciones,
// verificación, biometría y el portal por token. NO escucha mousemove ni sondeos: solo eventos de la persona.
import { usePathname } from "next/navigation";
import { useEffect, useRef } from "react";
import { getToken } from "@/lib/api/client";
import { ActivityHeartbeat, createLocalStorageStore } from "@/lib/session/activity-heartbeat";
import { esDentroDelAviso, esDescarteDelAviso, esVentanaSesionCerrada } from "@/lib/session/idle-clock";
import { sendHeartbeat } from "@/lib/session/send-heartbeat";

const RUTAS_SIN_LATIDO = ["/login", "/invite", "/verificacion", "/biometric", "/portal", "/manual"];

export function debeLatir(pathname: string | null): boolean {
  if (!pathname) return false;
  return !RUTAS_SIN_LATIDO.some((p) => pathname === p || pathname.startsWith(`${p}/`));
}

export function ActividadSesion() {
  const pathname = usePathname();
  const activo = debeLatir(pathname);
  const controller = useRef<ActivityHeartbeat | null>(null);
  const rutaAnterior = useRef<string | null>(pathname);

  useEffect(() => {
    if (!activo) return;
    const hb = new ActivityHeartbeat({ store: createLocalStorageStore(), send: sendHeartbeat });
    controller.current = hb;
    // `capture` para contar también clics en elementos que detienen la propagación (incluido el aviso de 55 min, HU-08).
    const registrar = (e: Event) => {
      // HU #14833: la X y Escape del aviso de 55 min solo lo ocultan; no reinician el reloj.
      if (esDentroDelAviso(e) || esDescarteDelAviso(e) || esVentanaSesionCerrada(e)) return;
      if (getToken()) hb.registerActivity();
    };
    const reintentar = () => hb.poke();
    document.addEventListener("click", registrar, true);
    document.addEventListener("keydown", registrar, true);
    window.addEventListener("online", reintentar);
    return () => {
      document.removeEventListener("click", registrar, true);
      document.removeEventListener("keydown", registrar, true);
      window.removeEventListener("online", reintentar);
      hb.dispose();
      controller.current = null;
    };
  }, [activo]);

  // Cambio de pantalla = actividad (no la carga inicial).
  useEffect(() => {
    if (rutaAnterior.current !== pathname) {
      rutaAnterior.current = pathname;
      if (getToken()) controller.current?.registerActivity();
    }
  }, [pathname]);

  return null;
}
