"use client";

import { useEffect, useState } from "react";
import { fetchMyApps, type SuiteApp } from "./apps";

/** Lo que hace falta de `me/apps` para armar el enlace; inyectable para las pruebas. */
export type CargarApps = (signal: AbortSignal) => Promise<SuiteApp[]>;

// Una sola carga por página: varios enlaces (una tabla de placas) comparten la misma lista.
let compartida: Promise<SuiteApp[]> | null = null;

/** Para las pruebas: olvida la lista compartida. */
export function olvidarAppsCompartidas() {
  compartida = null;
}

/** URL de la ficha de la placa en Flotas, o null si el usuario no tiene Flotas disponible (sin producto o «próximamente»). */
export function urlFichaFlotas(apps: SuiteApp[] | null, placa: string): string | null {
  const flotas = apps?.find((a) => a.code === "flotas" && !a.comingSoon);
  const limpia = placa.replace(/[^A-Za-z0-9]/g, "").toUpperCase();
  if (!flotas || !limpia) return null;
  return `${flotas.url.replace(/\/+$/, "")}/activos/vehiculo/${encodeURIComponent(limpia)}`;
}

/**
 * «Ver en Flotas»: enlace a la ficha de la placa en el producto Flotas (ADR-0102). La URL sale de los productos del usuario
 * (`/api/v1/platform/me/apps`), así que respeta el host de cada ambiente y no se muestra si la empresa no tiene Flotas o
 * si falla la carga. Abre en otra pestaña.
 */
export function EnlaceFlotas({ placa, className, cargar = fetchMyApps }: { placa: string; className?: string; cargar?: CargarApps }) {
  const [apps, setApps] = useState<SuiteApp[] | null>(null);

  useEffect(() => {
    const control = new AbortController();
    compartida ??= cargar(control.signal).catch(() => {
      compartida = null;
      return [] as SuiteApp[];
    });
    void compartida.then((lista) => {
      if (!control.signal.aborted) setApps(lista);
    });
    return () => control.abort();
  }, [cargar]);

  const href = urlFichaFlotas(apps, placa);
  if (!href) return null;
  return (
    <a href={href} target="_blank" rel="noopener noreferrer" className={className}>
      Ver en Flotas
    </a>
  );
}
