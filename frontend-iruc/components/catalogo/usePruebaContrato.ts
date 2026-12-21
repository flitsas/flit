"use client";

import { useState } from "react";
import { ApiError } from "@/lib/api";
import type { PruebaContrato } from "@/lib/catalogo/contrato";
import type { CatalogoRepositorio } from "@/lib/catalogo/repositorio";
import type { BorradorServicio } from "@/lib/catalogo/tipos";

export interface FalloPrueba {
  mensaje: string;
  reintentable: boolean;
}

/** Traduce el error de «probar-contrato» a lenguaje claro. */
export function falloDePrueba(error: unknown): FalloPrueba {
  if (error instanceof ApiError) {
    if (error.status === 400) {
      const campos = Object.values(error.errores ?? {}).flat();
      return { mensaje: campos.length > 0 ? campos.join(" ") : "Revisa los datos del servicio y vuelve a probar.", reintentable: false };
    }
    if (error.status === 403) return { mensaje: "No tienes permiso para probar servicios. Solo el Super Admin puede hacerlo.", reintentable: false };
    if (error.status === 429) return { mensaje: "Hiciste demasiadas pruebas seguidas. Espera un minuto y vuelve a intentarlo.", reintentable: true };
    if (error.status === 502) return { mensaje: error.detalle ?? "El proveedor no respondió. El contrato guardado no cambió.", reintentable: true };
    if (error.status === 503)
      return { mensaje: "La prueba no está disponible en este ambiente: falta configurar la empresa de pruebas o el dato de ejemplo.", reintentable: false };
  }
  return { mensaje: "No se pudo hacer la prueba. Intenta de nuevo en unos segundos.", reintentable: true };
}

/**
 * Estado de la prueba con el proveedor. El resultado y el error quedan atados a la configuración que se probó (`clave`):
 * si el formulario cambia, dejan de mostrarse y el comprobante no se envía.
 */
export function usePruebaContrato(repo: CatalogoRepositorio, clave: string) {
  const [probando, setProbando] = useState(false);
  const [resultado, setResultado] = useState<(PruebaContrato & { clave: string }) | null>(null);
  const [fallo, setFallo] = useState<(FalloPrueba & { clave: string }) | null>(null);

  const probar = async (codigo: string, borrador: BorradorServicio) => {
    if (probando) return;
    setProbando(true);
    setFallo(null);
    try {
      const prueba = await repo.probarContrato(codigo, borrador);
      setResultado({ ...prueba, clave });
    } catch (error) {
      setFallo({ ...falloDePrueba(error), clave });
    } finally {
      setProbando(false);
    }
  };

  return {
    probando,
    prueba: resultado?.clave === clave ? resultado : null,
    fallo: fallo?.clave === clave ? fallo : null,
    probar,
    descartar: () => setResultado(null),
  };
}
