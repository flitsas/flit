"use client";

import { useCallback, useEffect, useId, useRef, useState } from "react";
import Link from "next/link";
import { usePathname } from "next/navigation";
import { Icono } from "@flit/ui/Icono";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { cargarAvisos, ETIQUETA_FRENTE, marcarAvisosLeidos, type Aviso } from "@/lib/alertas/api";

type Estado = { tipo: "cargando" } | { tipo: "error" } | { tipo: "listo"; noLeidos: number; filas: Aviso[] };

const FOCO = "focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--di-action)]";
const FECHA = new Intl.DateTimeFormat("es-CO", { dateStyle: "medium", timeStyle: "short", timeZone: "America/Bogota" });
const fecha = (iso: string) => {
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? "" : FECHA.format(d);
};

const ORDEN_FRENTES = ["soat", "rtm", "impuesto", "comparendos"];

/** Campana superior de avisos de Flotas en headerActions de SuiteShell. */
export function CampanaAvisosFlotas() {
  const pathname = usePathname() ?? "/";
  const id = useId();
  const [estado, setEstado] = useState<Estado>({ tipo: "cargando" });
  const [intento, setIntento] = useState(0);
  const [abierto, setAbierto] = useState(false);
  const [marcando, setMarcando] = useState(false);
  const botonRef = useRef<HTMLButtonElement>(null);
  const contenedorRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const controller = new AbortController();
    cargarAvisos(controller.signal).then(
      (b) => {
        if (!controller.signal.aborted) setEstado({ tipo: "listo", noLeidos: b.noLeidos, filas: b.filas });
      },
      () => {
        if (!controller.signal.aborted) setEstado({ tipo: "error" });
      },
    );
    return () => controller.abort();
  }, [pathname, intento]);

  useEffect(() => {
    if (!abierto) return;
    const fuera = (e: MouseEvent) => {
      if (contenedorRef.current && !contenedorRef.current.contains(e.target as Node)) setAbierto(false);
    };
    document.addEventListener("mousedown", fuera);
    return () => document.removeEventListener("mousedown", fuera);
  }, [abierto]);

  const cerrarPanel = () => {
    setAbierto(false);
    botonRef.current?.focus();
  };

  const marcarTodos = useCallback(async () => {
    setMarcando(true);
    try {
      await marcarAvisosLeidos();
      setEstado((e) =>
        e.tipo === "listo"
          ? { tipo: "listo", noLeidos: 0, filas: e.filas.map((f) => ({ ...f, leido: true })) }
          : e,
      );
    } catch {
      // Silencioso; se reintenta al abrir de nuevo.
    } finally {
      setMarcando(false);
    }
  }, []);

  const marcarUno = useCallback((aviso: Aviso) => {
    setAbierto(false);
    if (aviso.leido) return;
    setEstado((e) =>
      e.tipo === "listo"
        ? {
            tipo: "listo",
            noLeidos: Math.max(0, e.noLeidos - 1),
            filas: e.filas.map((f) => (f.id === aviso.id ? { ...f, leido: true } : f)),
          }
        : e,
    );
    marcarAvisosLeidos([aviso.id]).catch(() => {});
  }, []);

  const noLeidos = estado.tipo === "listo" ? estado.noLeidos : 0;
  const filas = estado.tipo === "listo" ? estado.filas : [];

  const grupos = ORDEN_FRENTES.map((frente) => ({
    frente,
    etiqueta: ETIQUETA_FRENTE[frente] ?? frente.toUpperCase(),
    items: filas.filter((f) => f.frente === frente),
  })).filter((g) => g.items.length > 0);

  const otros = filas.filter((f) => !ORDEN_FRENTES.includes(f.frente));
  if (otros.length > 0) grupos.push({ frente: "otros", etiqueta: "Otros avisos", items: otros });

  return (
    <div ref={contenedorRef} className="suite-ancla">
      <button
        ref={botonRef}
        type="button"
        aria-label={noLeidos > 0 ? `Avisos de flota, ${noLeidos} sin leer` : "Avisos de flota"}
        aria-expanded={abierto}
        aria-controls={abierto ? `${id}-panel` : undefined}
        onClick={() => setAbierto((a) => !a)}
        onKeyDown={(e) => {
          if (e.key === "Escape" && abierto) {
            e.preventDefault();
            cerrarPanel();
          }
        }}
        className={`relative inline-flex size-10 items-center justify-center rounded-full text-[color:var(--di-text-primary)] hover:bg-[color:var(--di-accent-soft)] ${FOCO}`}
      >
        <Icono nombre="campana" size={20} />
        {noLeidos > 0 && (
          <span
            aria-hidden="true"
            className="absolute -right-0.5 -top-0.5 inline-flex min-w-5 items-center justify-center rounded-full bg-[color:var(--kit-rojo)] px-1 text-[11px] font-semibold tabular-nums text-white"
          >
            {noLeidos > 99 ? "99+" : noLeidos}
          </span>
        )}
      </button>

      {abierto && (
        <div
          id={`${id}-panel`}
          role="region"
          aria-label="Avisos de flota"
          onKeyDown={(e) => {
            if (e.key === "Escape") cerrarPanel();
          }}
          className="suite-panel-barra w-80 max-w-[92vw] rounded-[var(--di-radius-modal)] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] shadow-[var(--kit-sombra)] sm:w-96"
        >
          <div className="flex items-center justify-between gap-2 border-b border-[color:var(--di-divider)] px-4 py-3">
            <div>
              <h2 className="text-sm font-semibold text-[color:var(--di-heading)]">Avisos de Flota</h2>
              <p className="text-xs text-[color:var(--di-text-secondary)]">
                {noLeidos > 0 ? `${noLeidos} sin leer` : "Todo al día"}
              </p>
            </div>
            {noLeidos > 0 && (
              <button
                type="button"
                disabled={marcando}
                onClick={() => void marcarTodos()}
                className={`rounded-full px-2.5 py-1 text-xs font-semibold text-[color:var(--di-action)] hover:bg-[color:var(--di-accent-soft)] ${FOCO}`}
              >
                {marcando ? "Marcando…" : "Marcar leídos"}
              </button>
            )}
          </div>

          {estado.tipo === "error" ? (
            <div className="flex flex-col items-start gap-2 p-4">
              <p className="text-sm font-semibold text-[color:var(--di-danger)]">No se pudieron cargar los avisos</p>
              <button
                type="button"
                onClick={() => {
                  setEstado({ tipo: "cargando" });
                  setIntento((n) => n + 1);
                }}
                className={`rounded-full px-3 py-1 text-xs font-semibold text-[color:var(--di-action)] hover:bg-[color:var(--di-accent-soft)] ${FOCO}`}
              >
                Reintentar
              </button>
            </div>
          ) : estado.tipo === "cargando" ? (
            <p aria-busy="true" className="p-4 text-sm text-[color:var(--di-text-secondary)]">
              Cargando avisos…
            </p>
          ) : grupos.length === 0 ? (
            <p className="p-4 text-sm text-[color:var(--di-text-secondary)]">No hay avisos recientes en la flota.</p>
          ) : (
            <div className="max-h-96 overflow-y-auto divide-y divide-[color:var(--di-divider)]">
              {grupos.map((g) => (
                <div key={g.frente} className="py-2">
                  <div className="flex items-center justify-between px-4 py-1">
                    <span className="text-[11px] font-semibold uppercase tracking-wide text-[color:var(--di-text-tertiary)]">
                      {g.etiqueta}
                    </span>
                    <span className="text-[11px] tabular-nums text-[color:var(--di-text-tertiary)]">{g.items.length}</span>
                  </div>
                  <ul>
                    {g.items.slice(0, 5).map((aviso) => (
                      <li key={aviso.id} className="px-4 py-2 hover:bg-[color:var(--di-accent-soft)]/50">
                        <Link
                          href={`/activos/vehiculo/${encodeURIComponent(aviso.placa)}`}
                          onClick={() => marcarUno(aviso)}
                          className="flex items-start gap-2.5"
                        >
                          <span
                            aria-hidden="true"
                            className={`mt-1.5 size-2 shrink-0 rounded-full ${aviso.leido ? "bg-transparent" : "bg-[color:var(--di-action)]"}`}
                          />
                          <div className="min-w-0 flex-1">
                            <div className="flex items-center gap-2">
                              <span className="font-mono text-xs font-semibold">{aviso.placa}</span>
                              <StatusBadge
                                tone={aviso.severidad === "alta" ? "danger" : "warning"}
                                label={aviso.severidad === "alta" ? "Crítico" : "Atención"}
                              />
                            </div>
                            <p className="mt-0.5 text-xs text-[color:var(--di-text-primary)]">{aviso.titulo}</p>
                            <time dateTime={aviso.creadoEn} className="text-[11px] tabular-nums text-[color:var(--di-text-tertiary)]">
                              {fecha(aviso.creadoEn)}
                            </time>
                          </div>
                        </Link>
                      </li>
                    ))}
                  </ul>
                </div>
              ))}
            </div>
          )}

          <div className="flex items-center justify-between border-t border-[color:var(--di-divider)] px-4 py-2.5">
            <Link
              href="/monitores"
              onClick={() => setAbierto(false)}
              className={`text-xs font-semibold text-[color:var(--di-text-secondary)] hover:underline ${FOCO}`}
            >
              Ir a Monitores
            </Link>
            <Link
              href="/configuracion/alertas"
              onClick={() => setAbierto(false)}
              className={`text-xs font-semibold text-[color:var(--di-action)] hover:underline ${FOCO}`}
            >
              Configurar alertas
            </Link>
          </div>
        </div>
      )}
    </div>
  );
}
