"use client";

import { useEffect, useState } from "react";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import { BarraConfiguracion } from "@/components/configuracion/BarraConfiguracion";
import { pesos } from "@/components/activos/utiles";
import { cargarSeguimientoResumen, type ResumenSeguimiento } from "@/lib/flota/oleada3";

/** /configuracion/seguimiento : consola de seguimiento de consultas, proveedores y costos estimados (Oleada 3). */
export function SeguimientoVista() {
  const [dias, setDias] = useState(30);
  const [datos, setDatos] = useState<ResumenSeguimiento | null>(null);
  const [error, setError] = useState(false);

  useEffect(() => {
    const control = new AbortController();
    cargarSeguimientoResumen(dias, control.signal)
      .then((d) => { setDatos(d); setError(false); })
      .catch(() => { if (!control.signal.aborted) setError(true); });
    return () => control.abort();
  }, [dias]);

  return (
    <div className="flex flex-col gap-5 pb-8">
      <CabeceraModulo
        titulo="Seguimiento de consultas y costos"
        descripcion="Control operativo del volumen de consultas por integración externa, revalidaciones RUNT y costo estimado."
        acciones={
          <div className="flex gap-1.5">
            {[7, 30, 90].map((d) => (
              <button
                key={d}
                type="button"
                onClick={() => setDias(d)}
                className={`rounded-lg border px-3 py-1.5 text-xs font-medium transition ${
                  dias === d
                    ? "border-[color:var(--di-action)] bg-[var(--di-action,#0b3d6e)] text-white"
                    : "border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] text-[color:var(--di-text-secondary)]"
                }`}
              >
                Últimos {d} días
              </button>
            ))}
          </div>
        }
      />
      <BarraConfiguracion />

      {error ? (
        <p role="alert" className="text-sm">No se pudo cargar el seguimiento de consultas.</p>
      ) : !datos ? (
        <p className="text-sm text-[color:var(--di-text-secondary)]">Cargando métricas…</p>
      ) : (
        <>
          <div className={METRICAS_GRID_CLS}>
            <TarjetaMetrica etiqueta="Ventana analizada" cifra={`${datos.ventanaDias} días`} />
            <TarjetaMetrica etiqueta="Consultas externas (Solo Flotas)" cifra={datos.totalConsultasExternas} />
            <TarjetaMetrica etiqueta="Costo estimado total" cifra={pesos(datos.costoTotalEstimadoCop)} pie="Estimación referencial COP" />
          </div>

          <section className="rounded-2xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
            <h2 className="mb-3 text-sm font-semibold">Consumo por integración</h2>
            <table className="w-full text-left text-xs">
              <thead>
                <tr className="border-b border-[color:var(--di-divider)] text-[color:var(--di-text-tertiary)]">
                  <th className="py-2 pr-2">Integración / Fuente</th>
                  <th className="py-2 pr-2 text-right">Consultas</th>
                  <th className="py-2 text-right">Costo estimado</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-[color:var(--di-divider)]">
                {datos.porIntegracion.map((item) => (
                  <tr key={item.integracion}>
                    <td className="py-2.5 pr-2 font-medium">{item.integracion}</td>
                    <td className="py-2.5 pr-2 text-right tabular-nums">{item.consultas.toLocaleString("es-CO")}</td>
                    <td className="py-2.5 text-right font-semibold tabular-nums">{pesos(item.costoEstimadoCop)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </section>
        </>
      )}
    </div>
  );
}
