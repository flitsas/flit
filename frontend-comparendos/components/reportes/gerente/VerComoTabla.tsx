"use client";

import { useState, type ReactNode } from "react";
import Link from "next/link";
import { Modal } from "@flit/ui";

export interface ColumnaTabla {
  titulo: string;
  /** Cifras a la derecha. */
  numero?: boolean;
}

export interface FilaTabla {
  clave: string;
  celdas: ReactNode[];
  /** Si la fila abre la bandeja, la primera celda es el enlace. */
  href?: string;
  ariaLabel?: string;
}

/**
 * «Ver como tabla» (Epic #14971): los mismos datos de una gráfica, en una tabla que se lee con lector de pantalla y con
 * teclado. Abre un Modal del kit (decisión de Samuel, revisión de forma): el panel no cambia de alto, el título del modal
 * es el del panel, Escape lo cierra y el foco vuelve al botón (lo hace el Modal). La tabla solo se dibuja al abrir.
 */
export function VerComoTabla({ titulo, columnas, filas }: { titulo: string; columnas: ColumnaTabla[]; filas: FilaTabla[] }) {
  const [abierta, setAbierta] = useState(false);
  if (filas.length === 0) return null;
  return (
    <>
      <button
        type="button"
        onClick={() => setAbierta(true)}
        aria-haspopup="dialog"
        data-testid="ver-como-tabla"
        className="mt-3 inline-flex min-h-11 items-center self-start text-sm font-semibold text-[color:var(--kit-azul-texto)] underline-offset-2 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--kit-azul-texto)]"
      >
        Ver como tabla
      </button>
      {abierta && (
        <Modal open onClose={() => setAbierta(false)} title={titulo} size="xl">
          <div className="overflow-x-auto">
            <table className="w-full border-collapse text-[0.8125rem]">
              <caption className="sr-only">{titulo}</caption>
              <thead>
                <tr>
                  {columnas.map((c) => (
                    <th
                      key={c.titulo}
                      scope="col"
                      className={`border-b border-[color:var(--di-border)] px-2 py-1.5 font-semibold text-[color:var(--di-text-primary)] ${c.numero ? "text-right" : "text-left"}`}
                    >
                      {c.titulo}
                    </th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {filas.map((f) => (
                  <tr key={f.clave}>
                    {f.celdas.map((celda, i) => (
                      <td
                        key={columnas[i]?.titulo ?? i}
                        className={`border-b border-[color:var(--di-border)] px-2 py-1.5 tabular-nums text-[color:var(--di-text-secondary)] ${columnas[i]?.numero ? "whitespace-nowrap text-right" : "text-left"}`}
                      >
                        {i === 0 && f.href ? (
                          <Link href={f.href} aria-label={f.ariaLabel} className="font-semibold text-[color:var(--kit-azul-texto)] underline-offset-2 hover:underline">
                            {celda}
                          </Link>
                        ) : (
                          celda
                        )}
                      </td>
                    ))}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </Modal>
      )}
    </>
  );
}
