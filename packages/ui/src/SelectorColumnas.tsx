"use client";

import { useEffect, useId, useRef, useState } from "react";
import { buttonClass } from "./Button";
import { Icono } from "./Icono";

export interface OpcionColumna {
  clave: string;
  texto: string;
}

/** Grupo de columnas con título (p. ej. «Datos del vehículo»). Las claves deben existir en `columnas`. */
export interface GrupoColumnas {
  titulo: string;
  claves: readonly string[];
}

/** Atajo que aplica un conjunto de columnas de una vez (p. ej. «Básica», «Completa»). */
export interface AtajoColumnas {
  texto: string;
  claves: readonly string[];
}

export interface SelectorColumnasProps {
  columnas: readonly OpcionColumna[];
  visibles: readonly string[];
  onCambio: (visibles: string[]) => void;
  /** Texto del botón. Sin esta prop dice «Columnas»; con `contador` añade « visibles (N de M)». */
  etiqueta?: string;
  /** Si es true el botón dice «Columnas visibles (N de M)». */
  contador?: boolean;
  /** Si se pasan, las casillas se muestran bajo el título de su grupo (las columnas sin grupo van al final). */
  grupos?: readonly GrupoColumnas[];
  /** Botones de selección rápida; aplican su conjunto (respetando el orden de `columnas`). */
  atajos?: readonly AtajoColumnas[];
  /** Aviso al intentar quitar la última columna marcada. */
  mensajeMinimo?: string;
  /** Nota fija al pie del panel. */
  nota?: string;
}

const MENSAJE_MINIMO = "Deje al menos una columna.";
const NOTA = "Debes mantener al menos una columna visible.";

/**
 * Botón de columnas con su lista de casillas (patrón de la tabla de Trámites, HU #13868; promovido a @flit/ui en la HU #15189).
 * Nunca deja cero columnas: la última marcada no se puede quitar y se avisa. Cierra con Escape (el foco vuelve al botón) o clic fuera.
 *
 * Uso: <SelectorColumnas columnas={[{ clave: "placa", texto: "Placa" }]} visibles={visibles} onCambio={setVisibles} />
 */
export function SelectorColumnas({
  columnas,
  visibles,
  onCambio,
  etiqueta = "Columnas",
  contador = false,
  grupos,
  atajos,
  mensajeMinimo = MENSAJE_MINIMO,
  nota = NOTA,
}: SelectorColumnasProps) {
  const [abierto, setAbierto] = useState(false);
  const [aviso, setAviso] = useState(false);
  // El panel (w-72) se abre hacia la izquierda cuando el botón está contra el borde derecho: así no se sale de la pantalla.
  const [haciaIzquierda, setHaciaIzquierda] = useState(false);
  const panel = useRef<HTMLDivElement>(null);
  const boton = useRef<HTMLButtonElement>(null);
  const id = useId();

  useEffect(() => {
    if (!abierto) return;
    const tecla = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        setAbierto(false);
        boton.current?.focus();
      }
    };
    const fuera = (e: MouseEvent) => {
      const t = e.target as Node;
      if (panel.current?.contains(t) || boton.current?.contains(t)) return;
      setAbierto(false);
    };
    document.addEventListener("keydown", tecla);
    document.addEventListener("mousedown", fuera);
    return () => {
      document.removeEventListener("keydown", tecla);
      document.removeEventListener("mousedown", fuera);
    };
  }, [abierto]);

  const emitir = (conjunto: ReadonlySet<string>) => onCambio(columnas.map((c) => c.clave).filter((k) => conjunto.has(k)));

  const alternar = (clave: string) => {
    const marcada = visibles.includes(clave);
    if (marcada && visibles.length <= 1) {
      setAviso(true);
      return;
    }
    setAviso(false);
    emitir(new Set(marcada ? visibles.filter((k) => k !== clave) : [...visibles, clave]));
  };

  const aplicarAtajo = (claves: readonly string[]) => {
    const validas = new Set(claves.filter((k) => columnas.some((c) => c.clave === k)));
    if (validas.size === 0) {
      setAviso(true);
      return;
    }
    setAviso(false);
    emitir(validas);
  };

  const porClave = new Map(columnas.map((c) => [c.clave, c] as const));
  const secciones: { titulo?: string; items: OpcionColumna[] }[] = [];
  if (grupos?.length) {
    const usadas = new Set<string>();
    for (const g of grupos) {
      const items = g.claves.flatMap((k) => (porClave.has(k) && !usadas.has(k) ? [porClave.get(k)!] : []));
      items.forEach((c) => usadas.add(c.clave));
      if (items.length) secciones.push({ titulo: g.titulo, items });
    }
    const resto = columnas.filter((c) => !usadas.has(c.clave));
    if (resto.length) secciones.push({ items: resto });
  } else {
    secciones.push({ items: [...columnas] });
  }

  const textoBoton = contador ? `${etiqueta === "Columnas" ? "Columnas visibles" : etiqueta} (${visibles.length} de ${columnas.length})` : etiqueta;

  return (
    <div className="relative">
      <button
        ref={boton}
        type="button"
        aria-haspopup="dialog"
        aria-expanded={abierto}
        aria-controls={abierto ? id : undefined}
        aria-label={contador ? undefined : "Columnas: elegir columnas visibles"}
        onClick={() => {
          setHaciaIzquierda((boton.current?.getBoundingClientRect().left ?? 0) + 288 > document.documentElement.clientWidth - 8);
          setAbierto((a) => !a);
        }}
        className={buttonClass({ variant: "secondary", size: "sm", className: "shrink-0 px-4" })}
      >
        <Icono nombre="rejilla" className="h-3.5 w-3.5" />
        {textoBoton}
      </button>
      {abierto && (
        <div
          ref={panel}
          id={id}
          role="dialog"
          aria-label="Elegir columnas visibles"
          className={`absolute ${haciaIzquierda ? "right-0" : "left-0"} top-full z-30 mt-1 flex max-h-[min(70vh,28rem)] w-72 flex-col overflow-clip rounded-[var(--di-radius-modal)] bg-card text-foreground shadow-[var(--shadow-modal)]`}
        >
          <div className="relative flex shrink-0 items-baseline justify-between gap-2 overflow-clip border-b border-[color:var(--di-border)] bg-card px-5 py-3.5 text-[color:var(--di-heading)]">
            <span className="text-sm font-semibold">Columnas</span>
            <span className="rounded-full bg-[color:var(--kit-hover)] px-2 py-0.5 text-[11px] tabular-nums text-[color:var(--kit-azul-texto)]">
              {visibles.length} de {columnas.length}
            </span>
          </div>
          {atajos?.length ? (
            <div className="flex shrink-0 flex-wrap gap-1.5 border-b border-[color:var(--di-divider)] px-5 py-2.5" role="group" aria-label="Selección rápida">
              {atajos.map((a) => (
                <button
                  key={a.texto}
                  type="button"
                  onClick={() => aplicarAtajo(a.claves)}
                  className="rounded-full bg-[color:var(--kit-hover)] px-3 py-1 text-xs font-semibold text-[color:var(--kit-azul-texto)] transition hover:brightness-95 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--kit-azul-relleno)]"
                >
                  {a.texto}
                </button>
              ))}
            </div>
          ) : null}
          <div className="min-h-0 flex-1 overflow-y-auto px-2 py-2">
            {secciones.map((s, i) => (
              <div key={s.titulo ?? `resto-${i}`} role={s.titulo ? "group" : undefined} aria-label={s.titulo}>
                {s.titulo && <p className="px-2 pb-1 pt-2 text-[11px] font-semibold uppercase tracking-wide text-muted-foreground">{s.titulo}</p>}
                {s.items.map((c) => {
                  const marcada = visibles.includes(c.clave);
                  const unica = marcada && visibles.length <= 1;
                  return (
                    <label
                      key={c.clave}
                      className={`flex items-center gap-2.5 rounded-lg px-2 py-1.5 text-xs transition hover:bg-secondary focus-within:outline-2 focus-within:outline-[var(--kit-azul-relleno)] ${unica ? "cursor-not-allowed opacity-60" : "cursor-pointer"}`}
                    >
                      <input
                        type="checkbox"
                        checked={marcada}
                        aria-disabled={unica || undefined}
                        onChange={() => alternar(c.clave)}
                        className="h-3.5 w-3.5 shrink-0 accent-flit-brand"
                      />
                      <span className="min-w-0 flex-1 truncate">{c.texto}</span>
                    </label>
                  );
                })}
              </div>
            ))}
          </div>
          <div role="status" aria-live="polite" className="shrink-0 px-5 text-[11px] font-semibold text-[color:var(--kit-naranja-boton)]">
            {aviso ? <p className="pt-2">{mensajeMinimo}</p> : null}
          </div>
          <p className="shrink-0 border-t border-[color:var(--di-divider)] px-5 py-2.5 text-[11px] text-muted-foreground">{nota}</p>
        </div>
      )}
    </div>
  );
}
