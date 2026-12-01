import { useEffect, useState } from "react";

export type Tema = "claro" | "oscuro" | "sistema";
const leer = (): Tema => { try { const value = localStorage.getItem("tema"); return value === "claro" || value === "oscuro" ? value : "sistema"; } catch { return "sistema"; } };
const sistemaOscuro = () => window.matchMedia("(prefers-color-scheme: dark)").matches;
const aplicar = (tema: Tema) => {
  const oscuro = tema === "oscuro" || (tema === "sistema" && sistemaOscuro());
  document.documentElement.setAttribute("data-theme", oscuro ? "dark" : "light");
  document.querySelector('meta[name="theme-color"]')?.setAttribute("content", oscuro ? "#0c1424" : "#4f74c9");
};

/** Tema de la plataforma: claro, oscuro o el del sistema. Se guarda en este equipo y sigue al sistema si cambia. */
export function useTema(): { tema: Tema; oscuro: boolean; cambiar: (tema: Tema) => void } {
  const [tema, setTema] = useState<Tema>(leer);
  const [oscuro, setOscuro] = useState(() => document.documentElement.getAttribute("data-theme") === "dark");
  useEffect(() => {
    aplicar(tema);
    setOscuro(document.documentElement.getAttribute("data-theme") === "dark");
    if (tema !== "sistema") return;
    const media = window.matchMedia("(prefers-color-scheme: dark)");
    const seguir = () => { aplicar("sistema"); setOscuro(sistemaOscuro()); };
    media.addEventListener("change", seguir);
    return () => media.removeEventListener("change", seguir);
  }, [tema]);
  const cambiar = (next: Tema) => { try { if (next === "sistema") localStorage.removeItem("tema"); else localStorage.setItem("tema", next); } catch { /* sin almacenamiento: vale para esta visita */ } setTema(next); };
  return { tema, oscuro, cambiar };
}
