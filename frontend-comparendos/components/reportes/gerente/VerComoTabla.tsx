import Link from "next/link";
import type { ReactNode } from "react";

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
 * teclado. Es un <details> nativo (sin JS); el resumen mide 44 px de alto para el dedo y la tabla se desplaza sola si es
 * ancha, sin desbordar el panel (MAIA).
 */
export function VerComoTabla({ titulo, columnas, filas }: { titulo: string; columnas: ColumnaTabla[]; filas: FilaTabla[] }) {
  if (filas.length === 0) return null;
  return (
    <details className="mt-3 text-sm" data-testid="ver-como-tabla">
      <summary className="inline-flex min-h-11 cursor-pointer items-center font-semibold text-[color:var(--kit-azul-texto)] focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--kit-azul-texto)]">
        Ver como tabla
      </summary>
      <div className="mt-2 overflow-x-auto">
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
    </details>
  );
}
