"use client";

import Link from "next/link";
import { InlineAlert } from "@flit/ui";
import { useSesion } from "@/components/ComparendosShell";
import { solucionDe } from "@/lib/armarCarta";
import type { Bloqueo } from "@/lib/dp";
import { tienePermiso } from "@/lib/sesion";

/** Lo que impide enviar y dónde se arregla. El enlace abre otra pestaña: aquí se conserva lo elegido. */
export function ListaBloqueos({ titulo, bloqueos, onRevisar }: { titulo: string; bloqueos: Bloqueo[]; onRevisar?: () => void }) {
  const { sesion } = useSesion();
  if (bloqueos.length === 0) return null;
  return (
    <InlineAlert tone="error" title={titulo} compact vivo={false}>
      <ul className="flex flex-col gap-1">
        {bloqueos.map((b) => {
          const solucion = solucionDe(b.codigo);
          return (
            <li key={b.codigo}>
              {b.mensaje}{" "}
              {solucion && tienePermiso(sesion, solucion.permiso) && (
                <Link href={solucion.href} target="_blank" className="font-semibold underline">
                  {solucion.texto}
                </Link>
              )}
            </li>
          );
        })}
      </ul>
      {onRevisar && (
        <button type="button" className="mt-1 min-h-8 font-semibold underline" onClick={onRevisar}>
          Ya lo resolví, revisar de nuevo
        </button>
      )}
    </InlineAlert>
  );
}
