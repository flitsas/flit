import { useEffect, useState } from "react";

const actual = () => document.querySelector<HTMLScriptElement>('script[src*="/assets/index-"]')?.getAttribute("src") ?? "";

/**
 * Dice si ya hay una versión más nueva de la plataforma que la que tiene abierta esta pestaña. Compara el archivo
 * principal que la página cargó con el que el servidor entrega ahora.
 */
export function useVersionNueva(): boolean {
  const [nueva, setNueva] = useState(false);
  useEffect(() => {
    const cargada = actual();
    if (!cargada) return;
    let alive = true;
    const revisar = async () => {
      try {
        const html = await (await fetch("/", { cache: "no-store", headers: { Accept: "text/html" } })).text();
        const servida = /\/assets\/index-[^"']+\.js/.exec(html)?.[0];
        if (alive && servida && servida !== cargada) setNueva(true);
      } catch { /* sin conexión: se revisa en la próxima vuelta */ }
    };
    const timer = window.setInterval(revisar, 90_000);
    const visible = () => { if (document.visibilityState === "visible") void revisar(); };
    document.addEventListener("visibilitychange", visible);
    return () => { alive = false; window.clearInterval(timer); document.removeEventListener("visibilitychange", visible); };
  }, []);
  return nueva;
}
