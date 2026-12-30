"use client";

import { useCallback, useEffect, useMemo, useReducer, useState } from "react";
import {
  ERROR_FORMATO,
  interpretarPesos,
} from "@/components/admin/transit-offices/tarifario/interpretar-pesos";

/** Lo que el editor necesita de cada fila, además de lo que pinte la pantalla. */
export interface FilaMonto {
  clave: string;
  /** Cómo se nombra la fila en su campo, sus acciones y los avisos. */
  nombre: string;
  guardado: number | null;
  rowVersion: number | null;
  /** `false`: el valor guardado solo se puede retirar. */
  editable: boolean;
}

export interface CambioMonto<F extends FilaMonto> {
  fila: F;
  /** `null` retira el valor. */
  valor: number | null;
}

interface Borrador {
  texto: string;
  /** Valor guardado cuando se empezó a escribir, o el último que se mostró como choque. */
  base: number | null;
  /** El servidor cambió el valor mientras se editaba. */
  choque: boolean;
}

/** Resultado de volver a leer los datos con cambios sin guardar. */
export interface Conciliacion {
  choques: number;
  descartados: string[];
  quedan: number;
}

interface Estado<D> {
  datos: D | null;
  borradores: Readonly<Record<string, Borrador>>;
  errores: Readonly<Record<string, string>>;
  conciliacion: Conciliacion | null;
}

type Accion<D> =
  | { tipo: "leidos"; datos: D; pedida: boolean }
  | { tipo: "guardados"; datos: D }
  | { tipo: "escribir"; fila: FilaMonto; texto: string }
  | { tipo: "error"; clave: string; mensaje: string }
  | { tipo: "errores"; errores: Record<string, string> }
  | { tipo: "deshacer"; clave: string }
  | { tipo: "descartar" }
  | { tipo: "olvidar-conciliacion" };

const FORMATO_SIN_EJEMPLO = "No se reconoce el valor. Escribe solo pesos enteros, sin centavos ni signos.";
const MINIMO_UNO = "El valor mínimo es 1. Si no hay tarifa, deja el campo vacío.";

/** El texto común trae un monto de ejemplo; estas pantallas no sugieren cifras. */
export const sinEjemplo = (mensaje: string): string => (mensaje === ERROR_FORMATO ? FORMATO_SIN_EJEMPLO : mensaje);

export const textoGuardado = (fila: FilaMonto): string => (fila.guardado === null ? "" : String(fila.guardado));

/** Lee lo escrito: un valor, vacío (`null`) o un mensaje de error. */
export function leerMonto(texto: string, minimo: 0 | 1): { valor: number | null } | { error: string } {
  const pesos = interpretarPesos(texto);
  if (pesos.tipo === "error") return { error: sinEjemplo(pesos.mensaje) };
  if (pesos.tipo === "vacio") return { valor: null };
  return pesos.valor < minimo ? { error: MINIMO_UNO } : { valor: pesos.valor };
}

const sin = <T,>(mapa: Readonly<Record<string, T>>, clave: string): Record<string, T> => {
  const copia = { ...mapa };
  delete copia[clave];
  return copia;
};

/** Compara cada borrador con lo que trae ahora el servidor (spec #15299 §3.7). */
function conciliar(
  borradores: Readonly<Record<string, Borrador>>,
  antes: readonly FilaMonto[],
  ahora: readonly FilaMonto[],
): { borradores: Record<string, Borrador>; conciliacion: Conciliacion } {
  const nuevas = new Map(ahora.map((f) => [f.clave, f]));
  const quedan: Record<string, Borrador> = {};
  const descartados: string[] = [];
  let choques = 0;
  for (const fila of antes) {
    const borrador = borradores[fila.clave];
    if (!borrador) continue;
    const leido = leerMonto(borrador.texto, 0);
    if ("valor" in leido && leido.valor === fila.guardado) continue;
    const nueva = nuevas.get(fila.clave);
    const guardado = nueva?.guardado ?? null;
    if ("valor" in leido && leido.valor === guardado) continue;
    const retira = "valor" in leido && leido.valor === null;
    if (!nueva || (!nueva.editable && !retira)) {
      descartados.push(fila.nombre);
    } else if (guardado === borrador.base) {
      quedan[fila.clave] = borrador;
    } else {
      choques += 1;
      quedan[fila.clave] = { ...borrador, base: guardado, choque: true };
    }
  }
  return { borradores: quedan, conciliacion: { choques, descartados, quedan: Object.keys(quedan).length } };
}

function crearReductor<D>(filasDe: (datos: D) => readonly FilaMonto[]) {
  return (estado: Estado<D>, accion: Accion<D>): Estado<D> => {
    switch (accion.tipo) {
      case "leidos": {
        if (!estado.datos) return { ...estado, datos: accion.datos };
        const { borradores, conciliacion } = conciliar(estado.borradores, filasDe(estado.datos), filasDe(accion.datos));
        const errores = Object.fromEntries(Object.entries(estado.errores).filter(([clave]) => clave in borradores));
        const relevante = accion.pedida || conciliacion.choques > 0 || conciliacion.descartados.length > 0;
        return { datos: accion.datos, borradores, errores, conciliacion: relevante ? conciliacion : estado.conciliacion };
      }
      case "guardados":
        return { datos: accion.datos, borradores: {}, errores: {}, conciliacion: null };
      case "escribir": {
        const { clave, guardado } = accion.fila;
        const previo = estado.borradores[clave] ?? { base: guardado, choque: false };
        return {
          ...estado,
          borradores: { ...estado.borradores, [clave]: { ...previo, texto: accion.texto } },
          errores: sin(estado.errores, clave),
        };
      }
      case "error":
        return { ...estado, errores: { ...estado.errores, [accion.clave]: accion.mensaje } };
      case "errores":
        return { ...estado, errores: { ...estado.errores, ...accion.errores } };
      case "deshacer":
        return { ...estado, borradores: sin(estado.borradores, accion.clave), errores: sin(estado.errores, accion.clave) };
      case "descartar":
        return { ...estado, borradores: {}, errores: {}, conciliacion: null };
      case "olvidar-conciliacion":
        return { ...estado, conciliacion: null };
    }
  };
}

/** Pausa al escribir tras la que se actualiza el recuento de la barra. */
const PAUSA_MS = 500;

/**
 * Datos de un año con sus cambios sin guardar (spec #15299 §3.1). Guarda el texto escrito y lo compara como número con el
 * valor guardado. `filasDe` debe ser estable.
 */
export function useMontosEditables<D, F extends FilaMonto>(filasDe: (datos: D) => F[], minimo: 0 | 1) {
  const [reductor] = useState(() => crearReductor<D>(filasDe));
  const [estado, despachar] = useReducer(reductor, { datos: null, borradores: {}, errores: {}, conciliacion: null });
  const { datos, borradores, errores, conciliacion } = estado;
  const [pulso, setPulso] = useState(0);

  useEffect(() => {
    if (pulso === 0) return;
    const reloj = setTimeout(() => setPulso(0), PAUSA_MS);
    return () => clearTimeout(reloj);
  }, [pulso]);

  const filas = useMemo(() => (datos === null ? [] : filasDe(datos)), [datos, filasDe]);
  const { cambios, invalidas } = useMemo(() => {
    const cambios: CambioMonto<F>[] = [];
    const invalidas: { fila: F; error: string }[] = [];
    for (const fila of filas) {
      const borrador = borradores[fila.clave];
      if (!borrador) continue;
      const leido = leerMonto(borrador.texto, minimo);
      if ("error" in leido) invalidas.push({ fila, error: leido.error });
      else if (leido.valor !== fila.guardado) cambios.push({ fila, valor: leido.valor });
    }
    return { cambios, invalidas };
  }, [filas, borradores, minimo]);

  const leidos = useCallback((d: D, pedida: boolean) => despachar({ tipo: "leidos", datos: d, pedida }), []);

  return {
    datos,
    filas,
    /** Cambios que se pueden guardar. */
    cambios,
    /** Filas cuyo texto no se puede guardar, en el orden de la tabla. */
    invalidas,
    conciliacion,
    /** Se está escribiendo: el recuento espera a la pausa o a salir del campo. */
    escribiendo: pulso > 0,
    borradorDe: (fila: F) => borradores[fila.clave] as Readonly<Borrador> | undefined,
    errorDe: (fila: F) => errores[fila.clave] as string | undefined,
    leidos,
    guardados: (d: D) => despachar({ tipo: "guardados", datos: d }),
    escribir: (fila: F, texto: string) => {
      despachar({ tipo: "escribir", fila, texto });
      setPulso((n) => n + 1);
    },
    marcarError: (fila: F, mensaje: string) => despachar({ tipo: "error", clave: fila.clave, mensaje: sinEjemplo(mensaje) }),
    /** Al salir del campo: comprueba el valor y pone al día el recuento. */
    alSalir: (fila: F) => {
      setPulso(0);
      const invalida = invalidas.find((i) => i.fila.clave === fila.clave);
      if (invalida) despachar({ tipo: "error", clave: fila.clave, mensaje: invalida.error });
    },
    marcarInvalidas: () =>
      despachar({ tipo: "errores", errores: Object.fromEntries(invalidas.map((i) => [i.fila.clave, i.error])) }),
    deshacer: (fila: F) => despachar({ tipo: "deshacer", clave: fila.clave }),
    descartar: () => despachar({ tipo: "descartar" }),
    olvidarConciliacion: () => despachar({ tipo: "olvidar-conciliacion" }),
  };
}

export type MontosEditables<D, F extends FilaMonto> = ReturnType<typeof useMontosEditables<D, F>>;
