"use client";

import { useEffect, useState } from "react";
import { DescriptorAyuda } from "@/components/ui/DescriptorAyuda";
import { pesos } from "@/lib/flota/pilares";
import { cargarAgregadosPilares, type DepartamentoImpuestoAgregado } from "@/lib/flota/oleada3";

/** Concentración por departamento de Impuesto Vehicular (Oleada 3). */
export function PanelAgregadosImpuestos() {
  const [departamentos, setDepartamentos] = useState<DepartamentoImpuestoAgregado[]>([]);

  useEffect(() => {
    const control = new AbortController();
    cargarAgregadosPilares(control.signal)
      .then((d) => setDepartamentos(d.porDepartamento))
      .catch(() => undefined);
    return () => control.abort();
  }, []);

  if (departamentos.length === 0) return null;
  const max = Math.max(...departamentos.map((d) => d.placas), 1);

  return (
    <section aria-label="Concentración tributaria por departamento" className="rounded-2xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
      <div className="mb-3 flex items-center gap-2">
        <h3 className="text-sm font-semibold">Concentración por departamento / jurisdicción</h3>
        <DescriptorAyuda clave="impuestosEstado" />
      </div>
      <div className="grid gap-2.5 sm:grid-cols-2">
        {departamentos.map((d) => (
          <div key={d.departamento} className="rounded-xl border border-[color:var(--di-divider)] bg-[var(--di-surface)] p-3 text-xs">
            <div className="flex items-center justify-between gap-2">
              <span className="font-semibold">{d.departamento}</span>
              <span className="tabular-nums text-[color:var(--di-text-secondary)]">
                {d.placas} placas · {d.conDeuda} en mora{d.coactivo > 0 ? ` · ${d.coactivo} coactivo` : ""}
              </span>
            </div>
            <div className="mt-1.5 h-2 overflow-hidden rounded-full bg-[var(--di-divider)]">
              <div className="h-full rounded-full bg-[var(--di-action,#0b3d6e)]" style={{ width: `${Math.round((d.placas / max) * 100)}%` }} />
            </div>
            {d.total > 0 && <p className="mt-1 text-right font-semibold tabular-nums">{pesos(d.total)}</p>}
          </div>
        ))}
      </div>
    </section>
  );
}
