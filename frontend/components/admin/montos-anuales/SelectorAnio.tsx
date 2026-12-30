"use client";

import Link from "next/link";
import { useEffect, useId, useState, type ReactNode } from "react";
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

/**
 * Año tarifario y, debajo, lo que depende de él. Pregunta antes de cambiar de año con cambios sin guardar. El año se fija al
 * llegar la lista: desde ahí solo lo cambia el selector, porque un enlace a la misma pantalla sin `year` perdería lo escrito.
 */
export function SelectorAnio({
  pedido = null,
  onElegido,
  pendientes,
  ocupado,
  onReintentar,
  children,
}: {
  /** Año de la URL, si la pantalla lo lleva ahí. Solo cuenta al entrar. */
  pedido?: string | null;
  /** Pone en la URL el año que se ve, cuando no coincide. Debe ser estable. */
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

  const anio = elegido ?? (lista && anioInicial(pedido, lista));
  if (anio !== elegido) setElegido(anio);
  // El año elegido sigue en la lista aunque lo hayan quitado: lo escrito no se pierde hasta que se elija otro.
  const anios = [...new Set([...(lista?.items.map((a) => a.year) ?? []), ...(anio === null ? [] : [anio])])].sort(
    (a, b) => b - a,
  );

  function elegir(nuevo: number) {
    setPropuesto(null);
    setElegido(nuevo);
  }

  useEffect(() => {
    if (anio !== null && pedido !== String(anio)) onElegido?.(anio);
  }, [anio, pedido, onElegido]);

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
        lectura.recargar();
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
          {children(anio, lectura.recargar)}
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
