"use client";

import { useEffect, useState } from "react";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { BarraConfiguracion } from "@/components/configuracion/BarraConfiguracion";
import { useToast } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import { cargarConfigNits, guardarConfigNits, type ConfiguracionNits, type NitEmpresaItem } from "@/lib/flota/oleada3";

/** /configuracion/nits : gestión de NITs propios y modalidad de flota (mismo_nit vs. multi_nit) en core-flotas. */
export function ConfiguracionNitsVista({ puedeGestionar }: { puedeGestionar: boolean }) {
  const toast = useToast();
  const [cfg, setCfg] = useState<ConfiguracionNits | null>(null);
  const [modalidad, setModalidad] = useState<"mismo_nit" | "multi_nit">("mismo_nit");
  const [nits, setNits] = useState<NitEmpresaItem[]>([]);
  const [nuevoNit, setNuevoNit] = useState("");
  const [nuevoDv, setNuevoDv] = useState("");
  const [nuevaRazon, setNuevaRazon] = useState("");
  const [guardando, setGuardando] = useState(false);

  useEffect(() => {
    const control = new AbortController();
    cargarConfigNits(control.signal)
      .then((d) => {
        setCfg(d);
        setModalidad(d.modalidad);
        setNits(d.nits);
      })
      .catch(() => undefined);
    return () => control.abort();
  }, []);

  const agregar = () => {
    const base = nuevoNit.replace(/\D/g, "");
    if (base.length < 6) {
      toast.show("Escribe un NIT válido (solo dígitos, mínimo 6).", "error");
      return;
    }
    if (nits.some((n) => n.nitBase === base)) {
      toast.show("Ese NIT ya está en la lista.", "error");
      return;
    }
    setNits((prev) => [
      ...prev,
      {
        nitBase: base,
        digitoVerificacion: nuevoDv.trim().slice(0, 1) || null,
        razonSocial: nuevaRazon.trim() || null,
        activo: true,
        esPrincipal: prev.length === 0,
      },
    ]);
    setNuevoNit("");
    setNuevoDv("");
    setNuevaRazon("");
  };

  const guardar = async () => {
    if (!cfg) return;
    setGuardando(true);
    try {
      const res = await guardarConfigNits({
        modalidad,
        planCodigo: cfg.planCodigo,
        topeNits: modalidad === "multi_nit" ? Math.max(cfg.topeNits, 10) : 1,
        nits,
      });
      setCfg(res);
      setNits(res.nits);
      toast.show("Configuración de NITs guardada.");
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudo guardar la configuración.", "error");
    } finally {
      setGuardando(false);
    }
  };

  return (
    <div className="flex w-full flex-col gap-5 pb-8">
      <CabeceraModulo
        titulo="Configuración · NITs propios y modalidad"
        descripcion="Define qué NITs pertenecen a tu organización para diferenciar automáticamente Activos propios vs. vehículos administrados en Flota."
      />
      <BarraConfiguracion />

      {!cfg ? (
        <p className="text-sm text-[color:var(--di-text-secondary)]">Cargando configuración…</p>
      ) : (
        <div className="grid w-full gap-5 lg:grid-cols-[minmax(0,1fr)_minmax(0,1.4fr)]">
          <section className="flex flex-col gap-4 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <div>
                <h2 className="text-sm font-semibold">Modalidad de propiedad</h2>
                <p className="text-xs text-[color:var(--di-text-secondary)]">Plan actual: <strong>{cfg.planCodigo}</strong> · Tope: {cfg.topeNits} NIT(s)</p>
              </div>
              <StatusBadge tone="neutral" label={modalidad === "multi_nit" ? "Multi-NIT" : "Un solo NIT"} />
            </div>

            <div className="flex flex-col gap-3">
              <button
                type="button"
                disabled={!puedeGestionar}
                onClick={() => setModalidad("mismo_nit")}
                className={`rounded-[9px] border p-3.5 text-left transition ${
                  modalidad === "mismo_nit"
                    ? "border-[color:var(--di-action)] bg-[color:var(--di-accent-soft)]/50"
                    : "border-[color:var(--di-border)]"
                }`}
              >
                <p className="text-xs font-semibold">Modalidad 1 · Mismo NIT</p>
                <p className="mt-1 text-[11px] text-[color:var(--di-text-secondary)]">Todos los activos propios pertenecen a un único NIT principal.</p>
              </button>
              <button
                type="button"
                disabled={!puedeGestionar}
                onClick={() => setModalidad("multi_nit")}
                className={`rounded-[9px] border p-3.5 text-left transition ${
                  modalidad === "multi_nit"
                    ? "border-[color:var(--di-action)] bg-[color:var(--di-accent-soft)]/50"
                    : "border-[color:var(--di-border)]"
                }`}
              >
                <p className="text-xs font-semibold">Modalidad 2 · Multi-NIT (Holdings / Leasing)</p>
                <p className="mt-1 text-[11px] text-[color:var(--di-text-secondary)]">Reconoce vehículos propios de varios NITs vinculados al mismo grupo.</p>
              </button>
            </div>
          </section>

          <section className="flex flex-col gap-4 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
            <h2 className="text-sm font-semibold">NITs registrados ({nits.length})</h2>
            {puedeGestionar && (
              <div className="grid gap-2 sm:grid-cols-[1fr_5rem_1.5fr_auto]">
                <input
                  value={nuevoNit}
                  onChange={(e) => setNuevoNit(e.target.value)}
                  placeholder="NIT (sin DV)"
                  className="rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface)] px-3 py-2 text-xs"
                />
                <input
                  value={nuevoDv}
                  onChange={(e) => setNuevoDv(e.target.value)}
                  maxLength={1}
                  placeholder="DV"
                  className="rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface)] px-3 py-2 text-xs"
                />
                <input
                  value={nuevaRazon}
                  onChange={(e) => setNuevaRazon(e.target.value)}
                  placeholder="Razón social (opcional)"
                  className="rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface)] px-3 py-2 text-xs"
                />
                <Button size="sm" variant="secondary" onClick={agregar}>+ Agregar</Button>
              </div>
            )}

            {nits.length === 0 ? (
              <EstadoVacio
                titulo="Sin NITs propios registrados"
                mensaje="Agrega al menos un NIT para que Flotas diferencie automáticamente tus Activos propios de los vehículos administrados."
                nivelTitulo={3}
              />
            ) : (
              <ul className="divide-y divide-[color:var(--di-divider)] text-xs">
                {nits.map((n) => (
                  <li key={n.nitBase} className="flex flex-wrap items-center justify-between gap-2 py-2.5">
                    <div className="flex items-center gap-2">
                      <span className="font-mono font-semibold">{n.nitBase}{n.digitoVerificacion ? `-${n.digitoVerificacion}` : ""}</span>
                      {n.razonSocial && <span className="text-[color:var(--di-text-secondary)]">{n.razonSocial}</span>}
                      {n.esPrincipal && <StatusBadge tone="success" label="Principal" />}
                    </div>
                    {puedeGestionar && (
                      <Button size="sm" variant="ghost" onClick={() => setNits((prev) => prev.filter((x) => x.nitBase !== n.nitBase))}>
                        Quitar
                      </Button>
                    )}
                  </li>
                ))}
              </ul>
            )}

            {puedeGestionar && (
              <div className="mt-auto flex justify-end pt-2">
                <Button onClick={() => void guardar()} cargando={guardando}>Guardar configuración</Button>
              </div>
            )}
          </section>
        </div>
      )}
    </div>
  );
}
