"use client";

import Link from "next/link";
import { useId, type ReactNode } from "react";
import { DataTable, usePaginacion } from "@flit/ui";
import { rutaDetalle } from "@/components/detalle/ruta";
import { Chip } from "@/components/ui/Chip";
import { formatoPesos } from "@/lib/format/date";
import { diaDeVencimiento, diaYHora } from "./textos";
import { ESTADO_RONDA, type DescuentoPorVencer, type Movimiento, type Ronda } from "./tipos";

const POR_PAGINA = 10;

function paginador(pg: ReturnType<typeof usePaginacion>, total: number) {
  return total > POR_PAGINA ? { page: pg.page, pageSize: pg.pageSize, totalCount: total, onPageChange: pg.setPage, onPageSizeChange: pg.setPageSize } : undefined;
}

function Seccion({ titulo, vacio, hayFilas, children, testId }: { titulo: string; vacio: string; hayFilas: boolean; children: ReactNode; testId: string }) {
  const id = useId();
  return (
    <section aria-labelledby={id} className="flex min-w-0 flex-col gap-3" data-testid={testId}>
      <h2 id={id} className="m-0 text-xl font-medium leading-tight text-[color:var(--kit-azul-texto)]">
        {titulo}
      </h2>
      {hayFilas ? children : <Vacio>{vacio}</Vacio>}
    </section>
  );
}

/** Sin filas: una línea basta, sin la tabla ni el dibujo del estado vacío. */
function Vacio({ children }: { children: ReactNode }) {
  return <p className="m-0 rounded-[9px] border border-[color:var(--di-border)] bg-card px-4 py-4 text-sm text-[color:var(--di-text-tertiary)]">{children}</p>;
}

/** Bajo 1024 px cada fila es una tarjeta con el dato a la derecha: lo que va en dos renglones se alinea igual. */
const DOS_RENGLONES_CLS = "flex min-w-0 flex-col max-lg:items-end max-lg:text-right";

/** Placa con enlace al detalle y, debajo, el número del comparendo. */
function Comparendo({ id, placa, numero, volver }: { id: string; placa: string | null; numero: string; volver: string }) {
  return (
    <span className={DOS_RENGLONES_CLS}>
      <Link href={rutaDetalle(id, { volver })} prefetch={false} className="w-fit font-semibold text-[color:var(--di-action)] underline underline-offset-2">
        {placa ?? "Sin placa"}
      </Link>
      <span className="break-all text-xs text-[color:var(--di-text-tertiary)]">{numero}</span>
    </span>
  );
}

export function TablaConsultas({ filas }: { filas: Ronda[] }) {
  const pg = usePaginacion(POR_PAGINA);
  return (
    <Seccion titulo="Consultas" vacio="No hubo consultas en este periodo." hayFilas={filas.length > 0} testId="seguimiento-consultas">
      <DataTable
        ariaLabel="Consultas del periodo"
        tarjeta={false}
        rows={pg.paginar(filas)}
        getRowKey={(r) => r.cicloId ?? `${r.fuente}:${r.cuando}`}
        minWidth={760}
        columns={[
          { key: "cuando", header: "Cuándo", cellClassName: "whitespace-nowrap", render: (r) => diaYHora(r.cuando) },
          {
            key: "fuente",
            header: "Fuente",
            render: (r) => (
              <span className={DOS_RENGLONES_CLS}>
                {r.fuente}
                {r.manual && <span className="text-xs text-[color:var(--di-text-tertiary)]">La pidió un usuario</span>}
              </span>
            ),
          },
          { key: "resultado", header: "Resultado", render: (r) => <Chip e={ESTADO_RONDA[r.estado]} /> },
          {
            key: "detalle",
            header: "Detalle",
            render: (r) => (
              <span className={`${DOS_RENGLONES_CLS} gap-1`}>
                {r.detalle}
                {r.tecnico && (
                  <details className="text-xs text-[color:var(--di-text-tertiary)]">
                    <summary className="w-fit cursor-pointer max-lg:ml-auto font-semibold text-[color:var(--di-action)]">Ver la respuesta de la fuente</summary>
                    <span className="mt-1 block whitespace-pre-line break-words">{r.tecnico}</span>
                  </details>
                )}
              </span>
            ),
          },
        ]}
        pagination={paginador(pg, filas.length)}
      />
    </Seccion>
  );
}

export function TablaMovimientos({ tipo, filas, volver }: { tipo: "entraron" | "salieron"; filas: Movimiento[]; volver: string }) {
  const pg = usePaginacion(POR_PAGINA);
  const entro = tipo === "entraron";
  return (
    <Seccion
      titulo={entro ? "Entraron" : "Salieron"}
      vacio={entro ? "No entró ningún comparendo en este periodo." : "No salió ningún comparendo en este periodo."}
      hayFilas={filas.length > 0}
      testId={`seguimiento-${tipo}`}
    >
      <DataTable
        ariaLabel={entro ? "Comparendos que entraron" : "Comparendos que salieron"}
        tarjeta={false}
        rows={pg.paginar(filas)}
        getRowKey={(m) => `${m.id}:${m.cuando}`}
        minWidth={560}
        columns={[
          { key: "comparendo", header: "Comparendo", render: (m) => <Comparendo id={m.id} placa={m.placa} numero={m.numero} volver={volver} /> },
          { key: "organismo", header: "Organismo", render: (m) => m.organismo || "—" },
          { key: "valor", header: "Valor", align: "right", render: (m) => formatoPesos(m.valor) },
          {
            key: "cuando",
            header: entro ? "Entró" : "Salió",
            render: (m) => (
              <span className={DOS_RENGLONES_CLS}>
                <span className="whitespace-nowrap">{diaYHora(m.cuando)}</span>
                <span className="text-xs text-[color:var(--di-text-tertiary)]">{m.motivo}</span>
              </span>
            ),
          },
        ]}
        pagination={paginador(pg, filas.length)}
      />
    </Seccion>
  );
}

export function TablaDescuentos({ filas, hoy, hastaAhora, volver }: { filas: DescuentoPorVencer[]; hoy: string; hastaAhora: boolean; volver: string }) {
  const pg = usePaginacion(POR_PAGINA);
  return (
    <Seccion
      titulo="Descuentos por vencer"
      vacio={hastaAhora ? "Ningún descuento vence hoy ni en los próximos dos días hábiles." : "Ningún descuento vencía ese día ni en los dos días hábiles siguientes."}
      hayFilas={filas.length > 0}
      testId="seguimiento-descuentos"
    >
      <DataTable
        ariaLabel="Descuentos por vencer"
        tarjeta={false}
        rows={pg.paginar(filas)}
        getRowKey={(d) => d.id}
        minWidth={640}
        columns={[
          { key: "comparendo", header: "Comparendo", render: (d) => <Comparendo id={d.id} placa={d.placa} numero={d.numero} volver={volver} /> },
          { key: "organismo", header: "Organismo", render: (d) => d.organismo || "—" },
          { key: "valor", header: "Valor", align: "right", render: (d) => formatoPesos(d.valor) },
          { key: "descuento", header: "Descuento", align: "right", render: (d) => `${d.porcentaje} %` },
          { key: "vence", header: "Vence", render: (d) => diaDeVencimiento(d.vence, hoy) },
        ]}
        pagination={paginador(pg, filas.length)}
      />
    </Seccion>
  );
}
