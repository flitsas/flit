"use client";

import { useCallback, useEffect, useState } from "react";
import { useRouter } from "next/navigation";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { Placa } from "@flit/ui/Placa";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { useToast } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import { conciliarLote, listarConciliacion, type ListadoConciliacion } from "@/lib/activos/api";
import { ESTADOS_ACTIVO, ESTADO_ACTIVO_TEXTO, type EstadoActivo } from "@/lib/activos/catalogos";
import { BarraActivos } from "./BarraActivos";
import { CAMPO, fecha, hoyISO } from "./utiles";

type FiltroConc = "por_conciliar" | "por_aclarar" | "fuera";

/** /activos/conciliacion : conciliación masiva del inventario de vehículos. */
export function ConciliacionVista({ puedeGestionar }: { puedeGestionar: boolean }) {
  const router = useRouter();
  const toast = useToast();
  const [filtro, setFiltro] = useState<FiltroConc>("por_conciliar");
  const [q, setQ] = useState("");
  const [busqueda, setBusqueda] = useState("");
  const [version, setVersion] = useState(0);
  const [datos, setDatos] = useState<ListadoConciliacion | null>(null);
  const [elegidas, setElegidas] = useState<Set<string>>(new Set());
  const [estadoDestino, setEstadoDestino] = useState<EstadoActivo>("traspasado");
  const [desde, setDesde] = useState("");
  const [nota, setNota] = useState("");
  const [ocupado, setOcupado] = useState(false);

  useEffect(() => {
    const t = setTimeout(() => setBusqueda(q), 300);
    return () => clearTimeout(t);
  }, [q]);

  useEffect(() => {
    const control = new AbortController();
    listarConciliacion({ filtro, q: busqueda }, control.signal)
      .then((r) => {
        setDatos(r);
        setElegidas(new Set());
      })
      .catch(() => undefined);
    return () => control.abort();
  }, [filtro, busqueda, version]);

  const recargar = useCallback(() => setVersion((v) => v + 1), []);

  const alternar = (placa: string) =>
    setElegidas((prev) => {
      const next = new Set(prev);
      if (next.has(placa)) next.delete(placa);
      else next.add(placa);
      return next;
    });

  const alternarTodos = () => {
    const filas = datos?.filas ?? [];
    if (elegidas.size === filas.length) setElegidas(new Set());
    else setElegidas(new Set(filas.map((f) => f.placa)));
  };

  const aplicarLote = async () => {
    if (elegidas.size === 0) return;
    setOcupado(true);
    try {
      const r = await conciliarLote({
        placas: Array.from(elegidas),
        estado: estadoDestino,
        nota,
        desde: desde || null,
      });
      toast.show(`Se conciliaron ${r.actualizados} vehículos como "${ESTADO_ACTIVO_TEXTO[r.estado]}".`);
      setNota("");
      setDesde("");
      recargar();
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudo conciliar el lote.", "error");
    } finally {
      setOcupado(false);
    }
  };

  const conteos = datos?.conteos;
  const filas = datos?.filas ?? [];

  return (
    <div className="flex flex-col gap-4 pb-8">
      <CabeceraModulo
        titulo="Conciliación del inventario"
        miga={[{ etiqueta: "Activos", href: "/activos" }, { etiqueta: "Conciliación" }]}
        descripcion="Depura en lote los vehículos que ya no figuran a nombre de la empresa en el RUNT o que requieren aclaración contable."
      />
      <BarraActivos />

      <div className="flex flex-wrap items-center gap-2">
        {[
          { k: "por_conciliar" as FiltroConc, l: "Ya no figuran a nombre de la empresa", c: conteos?.porConciliar },
          { k: "por_aclarar" as FiltroConc, l: "Por aclarar", c: conteos?.porAclarar },
          { k: "fuera" as FiltroConc, l: "Fuera del inventario", c: conteos?.fuera },
        ].map((p) => (
          <button
            key={p.k}
            type="button"
            onClick={() => setFiltro(p.k)}
            className={`rounded-full border px-3.5 py-1.5 text-xs font-medium transition ${
              filtro === p.k
                ? "border-[color:var(--di-action)] bg-[var(--kit-hover)] font-semibold text-[color:var(--di-action)]"
                : "border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] text-[color:var(--di-text-secondary)]"
            }`}
          >
            {p.l} {p.c !== undefined ? `(${p.c})` : ""}
          </button>
        ))}
      </div>

      <div className="flex flex-wrap items-center justify-between gap-3">
        <input
          type="search"
          value={q}
          onChange={(e) => setQ(e.target.value)}
          placeholder="Buscar placa…"
          className={`${CAMPO} !w-60`}
        />
        {puedeGestionar && elegidas.size > 0 && (
          <div className="flex flex-wrap items-center gap-2 rounded-xl border border-[color:var(--di-action)] bg-[color:var(--di-accent-soft)]/50 px-3 py-2 text-xs">
            <span className="font-semibold">{elegidas.size} seleccionadas</span>
            <select
              value={estadoDestino}
              onChange={(e) => setEstadoDestino(e.target.value as EstadoActivo)}
              aria-label="Nuevo estado"
              className="rounded border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] px-2 py-1 text-xs"
            >
              {ESTADOS_ACTIVO.map((v) => (
                <option key={v} value={v}>{ESTADO_ACTIVO_TEXTO[v]}</option>
              ))}
            </select>
            <input
              type="date"
              value={desde}
              max={hoyISO()}
              onChange={(e) => setDesde(e.target.value)}
              aria-label="Fecha desde"
              className="rounded border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] px-2 py-1 text-xs"
            />
            <input
              type="text"
              value={nota}
              maxLength={300}
              onChange={(e) => setNota(e.target.value)}
              placeholder="Nota opcional…"
              className="w-40 rounded border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] px-2 py-1 text-xs"
            />
            <Button size="sm" onClick={() => void aplicarLote()} cargando={ocupado}>
              Conciliar los elegidos
            </Button>
          </div>
        )}
      </div>

      {!datos ? (
        <p className="text-sm text-[color:var(--di-text-secondary)]">Cargando inventario…</p>
      ) : filas.length === 0 ? (
        <p className="rounded-xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-6 text-sm text-[color:var(--di-text-secondary)]">
          No hay vehículos en esta bandeja de conciliación.
        </p>
      ) : (
        <div className="overflow-x-auto rounded-2xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)]">
          <table className="w-full text-left text-sm">
            <thead>
              <tr className="border-b border-[color:var(--di-divider)] text-xs text-[color:var(--di-text-tertiary)]">
                {puedeGestionar && (
                  <th className="p-3 w-10">
                    <input type="checkbox" checked={elegidas.size === filas.length && filas.length > 0} onChange={alternarTodos} aria-label="Seleccionar todos" />
                  </th>
                )}
                <th className="p-3">Placa</th>
                <th className="p-3">Vehículo</th>
                <th className="p-3">Estado</th>
                <th className="p-3">Desde</th>
                <th className="p-3">Nota</th>
                <th className="p-3 text-right">Ficha</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-[color:var(--di-divider)]">
              {filas.map((f) => (
                <tr key={f.id} className="hover:bg-[color:var(--di-accent-soft)]/30">
                  {puedeGestionar && (
                    <td className="p-3">
                      <input type="checkbox" checked={elegidas.has(f.placa)} onChange={() => alternar(f.placa)} aria-label={`Seleccionar ${f.placa}`} />
                    </td>
                  )}
                  <td className="p-3">
                    <div className="flex items-center gap-2">
                      <Placa placa={f.placa} />
                      {f.otroPropietario && <StatusBadge tone="warning" label="Otro propietario" />}
                    </div>
                  </td>
                  <td className="p-3 text-xs">{[f.marca, f.linea].filter(Boolean).join(" ") || "—"}</td>
                  <td className="p-3"><StatusBadge tone="neutral" label={ESTADO_ACTIVO_TEXTO[f.estado]} /></td>
                  <td className="p-3 text-xs tabular-nums">{fecha(f.desde)}</td>
                  <td className="p-3 text-xs text-[color:var(--di-text-secondary)]">{f.nota ?? "—"}</td>
                  <td className="p-3 text-right">
                    <Button
                      size="sm"
                      variant="secondary"
                      onClick={() => router.push(`/activos/vehiculo/${encodeURIComponent(f.placa)}?tab=resumen&desde=conciliacion`)}
                    >
                      Ver ficha
                    </Button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}
