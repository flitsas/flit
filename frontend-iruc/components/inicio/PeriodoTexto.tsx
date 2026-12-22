"use client";

import { createContext, useContext, type ReactNode } from "react";

/**
 * Los bloques del Inicio hablan «del mes» cuando el periodo es el mes en curso. Con otro periodo (últimos 7 días, mes
 * pasado, rango propio) el mismo texto debe hablar «del periodo»: este adaptador reescribe las frases, sin que cada
 * bloque tenga que saber qué periodo se eligió.
 */
export function textoDePeriodo(texto: string, esMesActual: boolean): string {
  if (esMesActual) return texto;
  return texto
    .replace(/el mes pasado/g, "el periodo anterior")
    .replace(/Mes pasado/g, "Periodo anterior")
    .replace(/este mes/g, "este periodo")
    .replace(/Este mes/g, "Este periodo")
    .replace(/del mes/g, "del periodo")
    .replace(/en el mes/g, "en el periodo");
}

const Contexto = createContext(true);

export function PeriodoTextoProvider({ esMesActual, children }: { esMesActual: boolean; children: ReactNode }) {
  return <Contexto.Provider value={esMesActual}>{children}</Contexto.Provider>;
}

/** `tp("Gasto del mes")` → «Gasto del periodo» si el periodo elegido no es el mes en curso. */
export function usePeriodoTexto(): (texto: string) => string {
  const esMesActual = useContext(Contexto);
  return (texto) => textoDePeriodo(texto, esMesActual);
}
