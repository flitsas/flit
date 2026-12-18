"use client";

import { useCallback, useEffect, useState, type ReactNode } from "react";
import Link from "next/link";
import { Button } from "@flit/ui/Button";
import { Modal } from "@flit/ui/Modal";
import { useToast } from "@/components/Toast";
import { CAMPO, hoyISO } from "@/components/activos/utiles";
import { ApiError } from "@/lib/api";
import { cargarTablero, type TableroPesv } from "@/lib/pesv/api";

const SECCIONES = [
  { clave: "pasos", href: "/pesv", etiqueta: "Los 24 pasos" },
  { clave: "plan", href: "/pesv/plan?tab=plan", etiqueta: "Plan anual" },
  { clave: "metas", href: "/pesv/plan?tab=metas", etiqueta: "Metas" },
  { clave: "indicadores", href: "/pesv/indicadores?tab=indicadores", etiqueta: "Indicadores" },
  { clave: "hallazgos", href: "/pesv/plan?tab=hallazgos", etiqueta: "Hallazgos y mejora" },
  { clave: "infracciones", href: "/pesv/indicadores?tab=infracciones", etiqueta: "Infracciones por código" },
];

export function SeccionesPesv({ actual }: { actual: string }) {
  return (
    <nav aria-label="Secciones del PESV" className="flex flex-wrap gap-2 rounded-2xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-1.5">
      {SECCIONES.map((s) => {
        const activa = s.clave === actual || s.href === actual;
        return (
          <Link
            key={s.clave}
            href={s.href}
            aria-current={activa ? "page" : undefined}
            className={`rounded-xl px-3.5 py-2 text-xs font-medium transition ${
              activa
                ? "bg-[var(--di-action,#0b3d6e)] text-white shadow-sm"
                : "text-[color:var(--di-text-secondary)] hover:bg-[color:var(--di-accent-soft)]"
            }`}
          >
            {s.etiqueta}
          </Link>
        );
      })}
    </nav>
  );
}

/** Selector del año del plan (desde 2022, cuando empezó a regir la Res. 40595). */
export function SelectorAnio({ anio, onChange }: { anio: number; onChange: (a: number) => void }) {
  const actual = Number(hoyISO().slice(0, 4));
  const anios = Array.from({ length: actual - 2022 + 2 }, (_, i) => actual + 1 - i);
  return (
    <select value={anio} onChange={(e) => onChange(Number(e.target.value))} aria-label="Año del plan" className={`${CAMPO} !w-auto`}>
      {anios.map((a) => <option key={a} value={a}>{a}</option>)}
    </select>
  );
}

/** Tablero del PESV de un año; el resultado lleva su clave para no mostrar datos de otro año mientras carga. */
export function useTablero() {
  const [anio, setAnio] = useState(() => Number(hoyISO().slice(0, 4)));
  const [version, setVersion] = useState(0);
  const [resultado, setResultado] = useState<{ clave: string; datos?: TableroPesv; error?: boolean } | null>(null);
  const clave = `${anio}|${version}`;
  useEffect(() => {
    const control = new AbortController();
    cargarTablero(anio, control.signal)
      .then((datos) => setResultado({ clave, datos }))
      .catch(() => { if (!control.signal.aborted) setResultado({ clave, error: true }); });
    return () => control.abort();
  }, [clave, anio]);
  const recargar = useCallback(() => setVersion((v) => v + 1), []);
  return { anio, setAnio, recargar, cargando: resultado?.clave !== clave, error: resultado?.clave === clave && resultado.error, datos: resultado?.clave === clave ? resultado.datos : undefined };
}

/** Modal con guardar/cancelar, aviso de éxito y de error. */
export function FormModal({ titulo, descripcion, ok, onClose, onHecho, guardar, children }: {
  titulo: string; descripcion?: string; ok: string; onClose: () => void; onHecho: () => void; guardar: () => Promise<unknown>; children: ReactNode;
}) {
  const toast = useToast();
  const [enviando, setEnviando] = useState(false);
  const enviar = async () => {
    setEnviando(true);
    try { await guardar(); toast.show(ok); onHecho(); onClose(); } catch (e) { toast.show(e instanceof ApiError ? e.message : "No se pudo guardar.", "error"); } finally { setEnviando(false); }
  };
  return (
    <Modal open onClose={() => { if (!enviando) onClose(); }} title={titulo} description={descripcion} size="md" busy={enviando}
      footer={<div className="flex justify-end gap-2"><Button variant="ghost" onClick={onClose} disabled={enviando}>Cancelar</Button><Button onClick={() => void enviar()} cargando={enviando}>Guardar</Button></div>}>
      <div className="flex flex-col gap-3">{children}</div>
    </Modal>
  );
}

/** Ejecuta una acción corta (marcar, quitar) y avisa si falla. */
export function useAccion(onHecho: () => void) {
  const toast = useToast();
  return async (accion: () => Promise<unknown>) => {
    try { await accion(); onHecho(); } catch (e) { toast.show(e instanceof ApiError ? e.message : "No se pudo completar la acción.", "error"); }
  };
}
