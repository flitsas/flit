"use client";

import Link from "next/link";
import { useCallback, useId, useState, type ReactNode } from "react";
import { buttonClass } from "@flit/ui/Button";
import { UiStateBoundary } from "@/components/admin/UiStateBoundary";
import { INPUT_CLS, LABEL_CLS } from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import { otHubListPath } from "@/components/admin/transit-offices/ot-nav";
import { listarAniosTarifario, type AniosTarifario } from "@/lib/api/admin-ot-tarifario";
import { SalirSinGuardarModal } from "./SalirSinGuardarModal";
import { useLectura } from "./useLectura";

/** `pedido` si existe en la lista; si no, el año en curso; si no, el más reciente. */
function anioInicial(pedido: string | null, lista: AniosTarifario): number | null {
  const anios = lista.items.map((a) => a.year);
  return (
    anios.find((a) => String(a) === pedido) ??
    anios.find((a) => a === lista.currentYear) ??
    (anios.length > 0 ? Math.max(...anios) : null)
  );
}

/** Año tarifario y, debajo, lo que depende de él. Pregunta antes de cambiar de año con cambios sin guardar. */
export function SelectorAnio({
  pedido = null,
  onElegido,
  pendientes,
  ocupado,
  onReintentar,
  children,
}: {
  /** Año de la URL, si la pantalla lo lleva ahí. */
  pedido?: string | null;
  onElegido?: (anio: number) => void;
  pendientes: number;
  /** Se está guardando o recargando: no se puede cambiar de año. */
  ocupado: boolean;
  /** Lleva el foco a un sitio estable: el botón `Reintentar` desaparece. */
  onReintentar: () => void;
  children: (anio: number, releerAnios: () => void) => ReactNode;
}) {
  const id = useId();
  const [lista, setLista] = useState<AniosTarifario | null>(null);
  const lectura = useLectura(listarAniosTarifario, setLista);
  const [elegido, setElegido] = useState<number | null>(null);
  const [propuesto, setPropuesto] = useState<number | null>(null);

  const anio = lista ? (elegido ?? anioInicial(pedido, lista)) : null;
  // El año elegido sigue en la lista aunque lo hayan quitado: lo escrito no se pierde hasta que se elija otro.
  const anios = [...new Set([...(lista?.items.map((a) => a.year) ?? []), ...(anio === null ? [] : [anio])])].sort(
    (a, b) => b - a,
  );

  function elegir(nuevo: number) {
    setPropuesto(null);
    setElegido(nuevo);
    onElegido?.(nuevo);
  }

  const { recargar } = lectura;
  const releerAnios = useCallback(() => {
    // Fija el año visible: con la lista nueva, el año por defecto podría ser otro.
    setElegido(anio);
    recargar();
  }, [anio, recargar]);

  return (
    <UiStateBoundary
      status={lectura.status === "ready" && anio === null ? "empty" : lectura.status}
      emptyMessage="Primero crea el año en el tarifario de un organismo."
      emptyCta={
        <Link href={otHubListPath()} className={buttonClass({ size: "sm" })}>
          Ir a Organismos
        </Link>
      }
      errorMessage="No se pudieron cargar los años tarifarios."
      onRetry={() => {
        recargar();
        onReintentar();
      }}
    >
      {anio !== null && (
        <>
          <div className="w-full sm:w-48">
            <label htmlFor={id} className={LABEL_CLS}>
              Año tarifario
            </label>
            <select
              id={id}
              value={anio}
              onChange={(e) => {
                const nuevo = Number(e.target.value);
                if (pendientes > 0) setPropuesto(nuevo);
                else elegir(nuevo);
              }}
              disabled={ocupado}
              className={`${INPUT_CLS} disabled:cursor-not-allowed disabled:opacity-60`}
            >
              {anios.map((a) => (
                <option key={a} value={a}>
                  {a}
                </option>
              ))}
            </select>
          </div>
          {children(anio, releerAnios)}
          {propuesto !== null && (
            <SalirSinGuardarModal
              motivo={{ tipo: "anio", anio }}
              cambios={pendientes}
              onSeguir={() => setPropuesto(null)}
              onDescartar={() => elegir(propuesto)}
            />
          )}
        </>
      )}
    </UiStateBoundary>
  );
}
