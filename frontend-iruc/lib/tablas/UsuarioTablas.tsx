"use client";

import { createContext, useContext, type ReactNode } from "react";

const Contexto = createContext<string>("");

/** Id del usuario en sesión, para que las preferencias de tabla (columnas visibles) sean de cada persona. */
export function ProveedorUsuarioTablas({ usuarioId, children }: { usuarioId: string; children: ReactNode }) {
  return <Contexto.Provider value={usuarioId}>{children}</Contexto.Provider>;
}

export function useUsuarioTablas(): string {
  return useContext(Contexto);
}
