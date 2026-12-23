"use client";

import { useState } from "react";
import type { Carga } from "@/lib/useCarga";

/**
 * Lo último que llegó bien de una carga que se refresca sola. Un tropiezo de la red no borra lo que se está leyendo:
 * `desactualizada` lo avisa, y se mantiene mientras se reintenta para que el aviso no aparezca y desaparezca en cada vuelta.
 * Otra clave es otra búsqueda: no hereda los datos de la anterior.
 */
export function useUltimaBuena<T>(clave: string, carga: Carga<T>): { datos: T | null; desactualizada: boolean } {
  const [v, setV] = useState<{ clave: string; datos: T; fallo: boolean } | null>(null);
  const misma = v !== null && v.clave === clave;
  if (carga.estado === "ready" && carga.datos !== null && (!misma || v.fallo || v.datos !== carga.datos)) setV({ clave, datos: carga.datos, fallo: false });
  if (carga.estado === "error" && misma && !v.fallo) setV({ ...v, fallo: true });
  return { datos: misma ? v.datos : null, desactualizada: misma && v.fallo };
}
