"use client";

import { useEffect } from "react";
import { limpiarVisorDocumentoRetirado } from "@/lib/documents/open-document-tab";

/** Bug #14912 — desregistra una sola vez el service worker del visor retirado. No pinta nada. */
export function LimpiarVisorRetirado() {
  useEffect(() => {
    void limpiarVisorDocumentoRetirado();
  }, []);
  return null;
}
