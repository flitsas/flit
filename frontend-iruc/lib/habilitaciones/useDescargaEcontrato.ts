"use client";

import { useState } from "react";
import { useToast } from "@/components/Toast";
import { descargarArchivo } from "@/lib/exportar/descarga";
import { errorDelArchivo } from "./econtrato";
import type { HabilitacionesRepositorio } from "./repositorio";

/** Baja el econtrato con la sesión (fetch y blob). `descargando` es el id en curso; los fallos salen como aviso. */
export function useDescargaEcontrato(repo: Pick<HabilitacionesRepositorio, "descargarEcontrato">) {
  const avisar = useToast().show;
  const [descargando, setDescargando] = useState<string | null>(null);

  const descargar = async (id: string, nombre: string) => {
    setDescargando(id);
    try {
      descargarArchivo(nombre, new Uint8Array(await repo.descargarEcontrato(id)), "application/pdf");
    } catch (err) {
      avisar(errorDelArchivo(err), "error");
    } finally {
      setDescargando(null);
    }
  };

  return { descargando, descargar };
}
