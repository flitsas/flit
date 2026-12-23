"use client";

import { createContext, useContext, type ReactNode } from "react";

/**
 * Banderas de ambiente de Impuestos, leídas en el servidor en cada petición (la misma imagen corre en DEV, QA y PDN) y
 * pasadas al cliente por el layout. Apagadas por defecto: así quedan en QA y PDN mientras G-12 (ADR-0098) no esté
 * resuelto.
 * - `visorRunt`: botón «Ver respuesta RUNT completa» (C8).
 * - `atributosFlota`: energía y antigüedad en la vista Composición (F9); apagada = «No disponible en este ambiente».
 */
export interface Banderas {
  visorRunt: boolean;
  atributosFlota: boolean;
}

export const BANDERAS_APAGADAS: Banderas = { visorRunt: false, atributosFlota: false };

const BanderasContext = createContext<Banderas>(BANDERAS_APAGADAS);

export function BanderasProvider({ value, children }: { value: Banderas; children: ReactNode }) {
  return <BanderasContext.Provider value={value}>{children}</BanderasContext.Provider>;
}

export const useBanderas = (): Banderas => useContext(BanderasContext);
