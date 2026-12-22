"use client";

import { useEffect, useId, useLayoutEffect, useRef, useState, type ReactNode } from "react";
import { createPortal } from "react-dom";
import { condicionEsValida, partirValores, type ColumnaFiltro, type CondicionFiltro, type OpcionFiltro } from "@/lib/tablas/filtrar-filas";
import type { TablaFiltrosEstado } from "@/lib/tablas/useTablaFiltros";

// Filtro por columna para las tablas de IRUC: título + embudo que abre el editor de ESA columna.
// Va en un portal con posición fija porque el contenedor de la tabla recorta con `overflow`.

const PANEL_ANCHO = 264;
const CAMPO =
  "min-h-9 w-full rounded-lg border border-[color:var(--di-border)] bg-white px-2.5 py-1.5 text-xs font-normal normal-case tracking-normal text-[color:var(--di-text-primary)] focus:outline-none focus-visible:ring-2 focus-visible:ring-[color:var(--di-action)]";
const BOTON =
  "min-h-9 rounded-full px-4 py-1.5 text-xs font-semibold normal-case tracking-normal focus:outline-none focus-visible:ring-2 focus-visible:ring-[color:var(--di-action)]";

function EditorTexto({ inicial, onAplicar, onQuitar, id }: { inicial?: CondicionFiltro; onAplicar: (c: CondicionFiltro | null) => void; onQuitar: () => void; id: string }) {
  const [texto, setTexto] = useState(inicial?.tipo === "texto" ? inicial.texto : "");
  return (
    <>
      <label htmlFor={id} className="text-xs font-semibold normal-case text-[color:var(--di-text-secondary)]">
        Contiene (varios valores separados por coma)
      </label>
      <input id={id} className={CAMPO} value={texto} maxLength={100} onChange={(e) => setTexto(e.target.value)} />
      <Acciones onAplicar={() => onAplicar({ columnaId: "", tipo: "texto", texto: partirValores(texto).join(", ") })} onQuitar={onQuitar} />
    </>
  );
}

function EditorSeleccion({ opciones, inicial, onAplicar, onQuitar }: { opciones: readonly OpcionFiltro[]; inicial?: CondicionFiltro; onAplicar: (c: CondicionFiltro | null) => void; onQuitar: () => void }) {
  const [valores, setValores] = useState<string[]>(inicial?.tipo === "seleccion" ? inicial.valores : []);
  const alternar = (v: string) => setValores((prev) => (prev.includes(v) ? prev.filter((x) => x !== v) : [...prev, v]));
  return (
    <>
      <fieldset className="flex max-h-56 flex-col gap-1 overflow-y-auto">
        <legend className="sr-only">Valores a mostrar</legend>
        {opciones.map((o) => (
          <label key={o.value} className="flex min-h-9 items-center gap-2 rounded-md px-1.5 text-xs font-normal normal-case tracking-normal text-[color:var(--di-text-primary)]">
            <input type="checkbox" checked={valores.includes(o.value)} onChange={() => alternar(o.value)} />
            {o.label}
          </label>
        ))}
      </fieldset>
      <Acciones onAplicar={() => onAplicar({ columnaId: "", tipo: "seleccion", valores })} onQuitar={onQuitar} />
    </>
  );
}

function EditorFecha({ inicial, onAplicar, onQuitar, id }: { inicial?: CondicionFiltro; onAplicar: (c: CondicionFiltro | null) => void; onQuitar: () => void; id: string }) {
  const [desde, setDesde] = useState(inicial?.tipo === "fecha" ? inicial.desde : "");
  const [hasta, setHasta] = useState(inicial?.tipo === "fecha" ? inicial.hasta : "");
  const invertido = desde !== "" && hasta !== "" && desde > hasta;
  return (
    <>
      <div className="grid grid-cols-2 gap-2">
        <label className="flex flex-col gap-1 text-xs font-semibold normal-case text-[color:var(--di-text-secondary)]">
          Desde
          <input id={`${id}-desde`} type="date" className={CAMPO} value={desde} max={hasta || undefined} onChange={(e) => setDesde(e.target.value)} />
        </label>
        <label className="flex flex-col gap-1 text-xs font-semibold normal-case text-[color:var(--di-text-secondary)]">
          Hasta
          <input id={`${id}-hasta`} type="date" className={CAMPO} value={hasta} min={desde || undefined} onChange={(e) => setHasta(e.target.value)} />
        </label>
      </div>
      {invertido ? <p role="alert" className="text-xs text-[color:var(--di-danger,#b42318)]">La fecha inicial no puede ser posterior a la final.</p> : null}
      <Acciones disabled={invertido} onAplicar={() => onAplicar({ columnaId: "", tipo: "fecha", desde, hasta })} onQuitar={onQuitar} />
    </>
  );
}

function Acciones({ onAplicar, onQuitar, disabled }: { onAplicar: () => void; onQuitar: () => void; disabled?: boolean }) {
  return (
    <div className="flex justify-end gap-2 pt-1">
      <button type="button" className={`${BOTON} border border-[color:var(--di-border)] text-[color:var(--di-text-primary)] hover:bg-[color:var(--di-surface-muted,#f3f5f9)]`} onClick={onQuitar}>
        Quitar
      </button>
      <button type="button" disabled={disabled} className={`${BOTON} bg-[color:var(--di-action)] text-white hover:opacity-95 disabled:opacity-50`} onClick={onAplicar}>
        Aplicar
      </button>
    </div>
  );
}

export interface EncabezadoFiltrableProps {
  /** Definición de la columna filtrable (mismo `id` que el accesor de `filtrarFilas`). */
  columna: ColumnaFiltro;
  /** Título visible de la columna. */
  titulo: string;
  estado: TablaFiltrosEstado;
}

export function EncabezadoFiltrable({ columna, titulo, estado }: EncabezadoFiltrableProps) {
  const id = useId();
  const [abierto, setAbierto] = useState(false);
  const [pos, setPos] = useState<{ top: number; left: number } | null>(null);
  const botonRef = useRef<HTMLButtonElement>(null);
  const panelRef = useRef<HTMLDivElement>(null);
  const aplicada = estado.condicionDe(columna.id);
  const activa = aplicada !== undefined && condicionEsValida(aplicada);

  useLayoutEffect(() => {
    if (!abierto || !botonRef.current) return;
    const r = botonRef.current.getBoundingClientRect();
    const izquierda = Math.min(Math.max(8, r.right - PANEL_ANCHO), window.innerWidth - PANEL_ANCHO - 8);
    setPos({ top: r.bottom + 6, left: izquierda });
  }, [abierto]);

  useEffect(() => {
    if (!abierto) return;
    const alPulsar = (e: MouseEvent) => {
      const t = e.target as Node;
      if (panelRef.current?.contains(t) || botonRef.current?.contains(t)) return;
      setAbierto(false);
    };
    const alTecla = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        setAbierto(false);
        botonRef.current?.focus();
      }
    };
    document.addEventListener("mousedown", alPulsar);
    document.addEventListener("keydown", alTecla);
    return () => {
      document.removeEventListener("mousedown", alPulsar);
      document.removeEventListener("keydown", alTecla);
    };
  }, [abierto]);

  const cerrarCon = (c: CondicionFiltro | null) => {
    estado.aplicarColumna(columna.id, c ? { ...c, columnaId: columna.id } : null);
    setAbierto(false);
    botonRef.current?.focus();
  };
  const quitar = () => cerrarCon(null);
  const cuerpo = (() => {
    if (columna.tipo === "texto") return <EditorTexto id={`${id}-txt`} inicial={aplicada} onAplicar={cerrarCon} onQuitar={quitar} />;
    if (columna.tipo === "seleccion") return <EditorSeleccion opciones={columna.opciones ?? []} inicial={aplicada} onAplicar={cerrarCon} onQuitar={quitar} />;
    return <EditorFecha id={id} inicial={aplicada} onAplicar={cerrarCon} onQuitar={quitar} />;
  })();

  return (
    <span className="inline-flex items-center gap-1.5 normal-case">
      <span>{titulo}</span>
      <button
        ref={botonRef}
        type="button"
        aria-haspopup="dialog"
        aria-expanded={abierto}
        aria-label={`Filtrar ${titulo}${activa ? " (filtro activo)" : ""}`}
        onClick={() => setAbierto((v) => !v)}
        className={`inline-flex h-6 w-6 items-center justify-center rounded-md focus:outline-none focus-visible:ring-2 focus-visible:ring-[color:var(--di-action)] ${
          activa ? "bg-[color:var(--di-action)] text-white" : "text-[color:var(--di-text-tertiary)] hover:bg-[color:var(--di-surface-muted,#f3f5f9)]"
        }`}
      >
        <svg aria-hidden="true" viewBox="0 0 16 16" className="h-3.5 w-3.5" fill="currentColor">
          <path d="M1.5 2.5h13l-5 6v4.5l-3 1.5V8.5z" />
        </svg>
      </button>
      {abierto && pos
        ? createPortal(
            <div
              ref={panelRef}
              role="dialog"
              aria-label={`Filtro de ${titulo}`}
              style={{ top: pos.top, left: pos.left, width: PANEL_ANCHO }}
              className="fixed z-50 flex flex-col gap-2 rounded-xl border border-[color:var(--di-border)] bg-white p-3 text-left shadow-lg"
            >
              {cuerpo}
            </div>,
            document.body,
          )
        : null}
    </span>
  );
}

/** Encabezado filtrable para `DataTable`: busca la columna por `id` y devuelve su embudo; sin definición, el id tal cual. */
export function encabezadoFiltrable(columnas: readonly ColumnaFiltro[], id: string, estado: TablaFiltrosEstado): ReactNode {
  const columna = columnas.find((c) => c.id === id);
  if (!columna) return id;
  return <EncabezadoFiltrable columna={columna} titulo={columna.label} estado={estado} />;
}
