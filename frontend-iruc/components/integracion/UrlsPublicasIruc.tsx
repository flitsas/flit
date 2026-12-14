"use client";

import { createContext, useContext } from "react";

export interface UrlsPublicas {
  /** true cuando el layout ya leyó las URLs del ambiente en el servidor. */
  desdeServidor: boolean;
  api: string;
  identidad: string;
}

const Contexto = createContext<UrlsPublicas>({ desdeServidor: false, api: "", identidad: "" });

/** URLs públicas del ambiente, leídas en el servidor para que una sola imagen sirva DEV, QA y PDN. */
export function ProveedorUrlsIruc({
  api,
  identidad,
  children,
}: {
  api: string;
  identidad: string;
  children: React.ReactNode;
}) {
  return <Contexto.Provider value={{ desdeServidor: true, api, identidad }}>{children}</Contexto.Provider>;
}

export function useUrlsPublicasIruc(): UrlsPublicas {
  return useContext(Contexto);
}
