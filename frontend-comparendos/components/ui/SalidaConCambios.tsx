"use client";

import { useEffect, useState } from "react";
import { useRouter } from "next/navigation";
import { Modal } from "@flit/ui";
import { BOTON_CONTORNO_PELIGRO_CLS, BOTON_PRIMARIO_CLS, controlCls } from "@/components/ui/estilos";

/**
 * Con cambios sin guardar, pregunta antes de seguir un enlace de la aplicación o de cerrar la pestaña. El botón «atrás» del navegador no
 * pasa por aquí.
 */
export function SalidaConCambios({ sucio, onGuardar }: { sucio: boolean; onGuardar: () => Promise<boolean> }) {
  const router = useRouter();
  const [destino, setDestino] = useState<string | null>(null);
  const [ocupado, setOcupado] = useState(false);

  useEffect(() => {
    if (!sucio) return;
    const alCerrar = (e: BeforeUnloadEvent) => e.preventDefault();
    // En la fase de captura: antes de que el enlace de Next navegue por su cuenta.
    const alTocar = (e: MouseEvent) => {
      const a = e.target instanceof Element ? e.target.closest("a") : null;
      if (!a?.href || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey || (a.target && a.target !== "_self") || a.download) return;
      const url = new URL(a.href);
      if (url.origin !== window.location.origin || (url.pathname === window.location.pathname && url.search === window.location.search)) return;
      e.preventDefault();
      e.stopPropagation();
      setDestino(url.pathname + url.search + url.hash);
    };
    window.addEventListener("beforeunload", alCerrar);
    document.addEventListener("click", alTocar, true);
    return () => {
      window.removeEventListener("beforeunload", alCerrar);
      document.removeEventListener("click", alTocar, true);
    };
  }, [sucio]);

  if (!destino) return null;
  const quedarse = () => setDestino(null);
  const guardarYSalir = async () => {
    setOcupado(true);
    // Si no se pudo guardar, la pantalla de atrás dice por qué.
    const guardado = await onGuardar();
    setOcupado(false);
    if (guardado) router.push(destino);
    else quedarse();
  };
  return (
    <Modal
      icono="alerta"
      open
      onClose={quedarse}
      busy={ocupado}
      title="Tienes cambios sin guardar"
      footer={
        <div className="flex flex-wrap justify-end gap-2">
          <button type="button" className={controlCls(false)} onClick={quedarse} disabled={ocupado}>
            Seguir editando
          </button>
          <button type="button" className={BOTON_CONTORNO_PELIGRO_CLS} onClick={() => router.push(destino)} disabled={ocupado}>
            Salir sin guardar
          </button>
          <button type="button" className={BOTON_PRIMARIO_CLS} onClick={guardarYSalir} disabled={ocupado}>
            {ocupado ? "Guardando…" : "Guardar y salir"}
          </button>
        </div>
      }
    >
      <p className="text-sm">Si sales sin guardar, se pierde lo que escribiste desde la última vez que guardaste.</p>
    </Modal>
  );
}
