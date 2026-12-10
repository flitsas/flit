"use client";

import { useEffect, useState } from "react";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import { useSesion } from "@/components/ImpuestosShell";
import { apiFetch } from "@/lib/api";
import { useEmpresaSeleccionada } from "@/lib/empresaSeleccionada";
import { mensajeErrorFijo } from "@/lib/errores";

interface Resumen {
  placas: number;
  deuda: number;
  pendientes: number;
  pazYSalvo: number;
  descuentoInformado: number;
}

interface Vigencia {
  placa: string;
  periodo: string;
  departamento: string | null;
  estado: string;
  avaluo: number | null;
  impuesto: number | null;
  descuentos: number | null;
  total: number | null;
  vencimiento: string | null;
}

const pesos = (n: number | null) => (n === null ? "Sin dato" : new Intl.NumberFormat("es-CO", { style: "currency", currency: "COP", maximumFractionDigits: 0 }).format(n));

/** Cinco lecturas del libro por vigencia. No calcula ahorro: muestra el descuento que informó el portal. */
export default function PaginaGerencial() {
  const { sesion } = useSesion();
  const { empresa } = useEmpresaSeleccionada();
  const [resumen, setResumen] = useState<Resumen | null>(null);
  const [vigencias, setVigencias] = useState<Vigencia[]>([]);
  const [vista, setVista] = useState<"resumen" | "ahorro" | "flota" | "auditoria" | "proyeccion">("resumen");
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    const control = new AbortController();
    Promise.all([
      apiFetch<Resumen>("/gerencial/resumen", { signal: control.signal, empresa }),
      apiFetch<Vigencia[]>("/gerencial/vigencias", { signal: control.signal, empresa }),
    ])
      .then(([r, v]) => {
        setResumen(r);
        setVigencias(v);
      })
      .catch((e: unknown) => {
        if (!control.signal.aborted) setError(mensajeErrorFijo(e, "No se pudo cargar el reporte gerencial."));
      });
    return () => control.abort();
  }, [empresa]);

  const descripcion = sesion?.esSuperAdmin ? "Vista global de la compañía elegida. Sin compañía, la tuya." : sesion?.empresa.nombre;
  return (
    <>
      <CabeceraModulo titulo="Reportes gerenciales" icono="reportes" descripcion={descripcion} />
      <div className="mb-4 flex flex-wrap gap-2">
        {(["resumen", "ahorro", "flota", "auditoria", "proyeccion"] as const).map((id) => (
          <button key={id} type="button" className="rounded-full border px-3 py-1 text-sm" aria-pressed={vista === id} onClick={() => setVista(id)}>
            {id === "resumen" ? "Resumen" : id === "ahorro" ? "Descuento informado" : id === "flota" ? "Flota" : id === "auditoria" ? "Auditoría" : "Proyección"}
          </button>
        ))}
      </div>
      {error && <InlineAlert tone="error">{error}</InlineAlert>}
      {!resumen && !error && <VehicleLoader label="Cargando reporte…" />}
      {resumen && vista === "resumen" && (
        <ul className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
          <li>Placas con libro: {resumen.placas}</li>
          <li>Vigencias pendientes: {resumen.pendientes}</li>
          <li>Deuda informada: {pesos(resumen.deuda)}</li>
          <li>Paz y salvo por cruce: {resumen.pazYSalvo}</li>
        </ul>
      )}
      {resumen && vista === "ahorro" && <p>Descuento informado por el portal: {pesos(resumen.descuentoInformado)}. No se calcula un ahorro por prontitud.</p>}
      {resumen && vista === "flota" && <p>La energía y la antigüedad salen del RUNT completo cuando la ejecución lo guardó. Si no está, queda en Sin dato.</p>}
      {resumen && vista === "proyeccion" && <p>La proyección usa el avalúo informado. No reescribe el histórico con un porcentaje supuesto.</p>}
      {resumen && (vista === "auditoria" || vista === "ahorro" || vista === "flota") && (
        <table className="mt-4 w-full text-sm">
          <thead>
            <tr>
              <th>Placa</th><th>Vigencia</th><th>Estado</th><th>Total</th><th>Descuento</th><th>Avalúo</th>
            </tr>
          </thead>
          <tbody>
            {vigencias.map((v) => (
              <tr key={`${v.placa}-${v.periodo}`}>
                <td>{v.placa}</td>
                <td>{v.periodo}</td>
                <td>{v.estado === "PAZ_Y_SALVO" ? "Paz y salvo" : "Pendiente"}</td>
                <td>{pesos(v.total)}</td>
                <td>{pesos(v.descuentos)}</td>
                <td>{pesos(v.avaluo)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </>
  );
}
