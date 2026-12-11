"use client";

import { useCallback, useEffect, useId, useLayoutEffect, useRef, useState } from "react";

/**
 * Celda «Motivo del rechazo» de las bandejas de trámites (OT y gestor). UN solo render para ambas
 * tablas: cualquier mejora de visualización del motivo se aplica aquí, una sola vez.
 *
 * - No rechazado: «—».
 * - Rechazado sin motivo: «Sin motivo registrado».
 * - Rechazado con motivo: máximo 2 líneas con «…»; el motivo corto se ve entero. Solo cuando el texto
 *   realmente se corta aparece «Ver completo», que abre una ventanita con el motivo íntegro
 *   (y, si la fila lo trae, quién rechazó y cuándo). El texto completo también va en `title`.
 */
export function MotivoRechazoCelda({
  rechazado,
  motivo,
  testIdPrefix,
  rechazadoPor,
  rechazadoEn,
}: {
  rechazado: boolean;
  motivo?: string | null;
  /** Prefijo de los `data-testid` (`ot` en la bandeja del OT, `tramite` en la del gestor). */
  testIdPrefix: string;
  /** Opcionales: solo se muestran si la lista los trae (hoy no viajan; no se pide backend por esto). */
  rechazadoPor?: string | null;
  /** Fecha ya formateada DD/MM/YYYY HH:mm. */
  rechazadoEn?: string | null;
}) {
  const texto = motivo?.trim();
  const textoRef = useRef<HTMLSpanElement>(null);
  const disparadorRef = useRef<HTMLButtonElement>(null);
  const cerrarRef = useRef<HTMLButtonElement>(null);
  const [cortado, setCortado] = useState(false);
  const [abierto, setAbierto] = useState(false);
  const dialogId = useId();

  const medir = useCallback(() => {
    const el = textoRef.current;
    if (el) setCortado(el.scrollHeight > el.clientHeight);
  }, []);

  useLayoutEffect(() => {
    medir();
    const el = textoRef.current;
    if (!el || typeof ResizeObserver === "undefined") return;
    const ro = new ResizeObserver(medir);
    ro.observe(el);
    return () => ro.disconnect();
  }, [medir, texto]);

  const cerrar = useCallback(() => {
    setAbierto(false);
    disparadorRef.current?.focus();
  }, []);

  useEffect(() => {
    if (!abierto) return;
    cerrarRef.current?.focus();
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        e.stopPropagation();
        cerrar();
      }
    };
    document.addEventListener("keydown", onKey);
    return () => document.removeEventListener("keydown", onKey);
  }, [abierto, cerrar]);

  if (!rechazado) return <>—</>;
  if (!texto) {
    return (
      <span data-testid={`${testIdPrefix}-motivo-rechazo-vacio`} className="text-muted-foreground">
        Sin motivo registrado
      </span>
    );
  }

  const autor = [
    rechazadoPor?.trim() ? `Rechazado por ${rechazadoPor.trim()}` : null,
    rechazadoEn?.trim() || null,
  ]
    .filter(Boolean)
    .join(" · ");

  return (
    <span className="relative block max-w-[360px] text-left">
      <span
        ref={textoRef}
        data-testid={`${testIdPrefix}-motivo-rechazo`}
        title={texto}
        className="line-clamp-2 block whitespace-normal break-words"
      >
        {texto}
      </span>
      {cortado ? (
        <button
          ref={disparadorRef}
          type="button"
          data-testid={`${testIdPrefix}-motivo-rechazo-ver`}
          aria-haspopup="dialog"
          aria-expanded={abierto}
          aria-controls={abierto ? dialogId : undefined}
          onClick={(e) => {
            e.stopPropagation();
            setAbierto((v) => !v);
          }}
          className="inline-flex min-h-[28px] items-center text-xs text-[color:var(--di-action)] underline underline-offset-2 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-2"
        >
          Ver completo
        </button>
      ) : null}
      {abierto ? (
        <div
          id={dialogId}
          role="dialog"
          aria-label="Motivo del rechazo"
          className="absolute left-0 top-full z-20 mt-1 w-72 rounded-xl border bg-card p-3 shadow-[var(--kit-sombra)]"
          style={{ borderColor: "var(--badge-danger-border)" }}
          onClick={(e) => e.stopPropagation()}
        >
          <p className="text-xs font-semibold uppercase tracking-wide text-destructive">
            Motivo del rechazo
          </p>
          <p
            data-testid={`${testIdPrefix}-motivo-rechazo-completo`}
            className="mt-1 max-h-[220px] overflow-y-auto text-sm text-foreground"
            style={{ whiteSpace: "pre-line" }}
          >
            {texto}
          </p>
          {autor ? <p className="mt-2 text-xs text-muted-foreground">{autor}</p> : null}
          <div className="mt-2 flex justify-end">
            <button
              ref={cerrarRef}
              type="button"
              onClick={cerrar}
              className="inline-flex min-h-[28px] items-center rounded-md px-2 text-xs underline underline-offset-2 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
            >
              Cerrar
            </button>
          </div>
        </div>
      ) : null}
    </span>
  );
}
