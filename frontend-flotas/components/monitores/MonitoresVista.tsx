"use client";

import { useCallback, useEffect, useState } from "react";
import { useRouter, useSearchParams } from "next/navigation";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { DescriptorAyuda } from "@/components/ui/DescriptorAyuda";
import { InformePendientesModal } from "./InformePendientesModal";
import type { FiltroDocumentos } from "@/lib/flota/api";
import { enlaceConstanciaFlota, enlaceExporte } from "@/lib/flota/archivos";
import { cargarMonitores, type Monitores } from "@/lib/flota/monitores";
import { BarraMonitores, normalizarVista, type VistaMonitor } from "./BarraMonitores";
import { VistaFlota360 } from "./VistaFlota360";
import { VistaGerencial } from "./VistaGerencial";
import { VistaMonitorDocumento } from "./VistaMonitorDocumento";
import { VistaMonitorImpuestos } from "./VistaMonitorImpuestos";
import { VistaMonitorMultas } from "./VistaMonitorMultas";

/** /monitores : Consola integral de 6 lentes (Gerencial, Flota 360°, Seguros, RTM, Impuestos, Multas). */
export function MonitoresVista({ puedeGestionar = false }: { puedeGestionar?: boolean }) {
  const router = useRouter();
  const searchParams = useSearchParams();
  const vistaUrl = normalizarVista(searchParams?.get("vista"));
  const [vista, setVista] = useState<VistaMonitor>(vistaUrl);
  const [filtroDoc, setFiltroDoc] = useState<FiltroDocumentos>("");
  const [filtroMes, setFiltroMes] = useState<string>("");
  const [datos, setDatos] = useState<Monitores | null>(null);
  const [error, setError] = useState(false);
  const [version, setVersion] = useState(0);
  const [informeAbierto, setInformeAbierto] = useState(false);

  useEffect(() => {
    setVista(vistaUrl);
  }, [vistaUrl]);

  useEffect(() => {
    const control = new AbortController();
    cargarMonitores(control.signal)
      .then((d) => {
        setDatos(d);
        setError(false);
      })
      .catch(() => {
        if (!control.signal.aborted) setError(true);
      });
    return () => control.abort();
  }, [version]);

  const recargar = useCallback(() => setVersion((v) => v + 1), []);

  const cambiarVista = useCallback(
    (nueva: VistaMonitor, doc?: string) => {
      setVista(nueva);
      if (doc !== undefined) setFiltroDoc(doc as FiltroDocumentos);
      if (nueva !== "flota360") setFiltroMes("");
      const qs = new URLSearchParams(searchParams?.toString() ?? "");
      if (nueva === "gerencial") qs.delete("vista");
      else qs.set("vista", nueva);
      const destino = qs.toString() ? `/monitores?${qs}` : "/monitores";
      router.replace(destino, { scroll: false });
    },
    [router, searchParams],
  );

  const filtrarPorMes = useCallback(
    (mes: string) => {
      setFiltroMes(mes);
      setFiltroDoc("");
      cambiarVista("flota360");
    },
    [cambiarVista],
  );

  if (error) return <p role="alert">No se pudieron cargar los monitores. Intenta de nuevo en un momento.</p>;

  return (
    <div className="flex flex-col gap-5 pb-8">
      <CabeceraModulo
        titulo="Monitores de Flota"
        descripcion="Estado en tiempo real de documentos, impuestos, comparendos y riesgo patrimonial de toda la flota."
        acciones={
          <div className="flex flex-wrap items-center gap-2">
            <Button size="sm" variant="secondary" onClick={() => setInformeAbierto(true)}>
              Informe de pendientes
            </Button>
            <a
              className="inline-flex items-center gap-1 rounded-md border border-[color:var(--di-border)] px-3 py-2 text-xs font-medium hover:bg-[color:var(--di-accent-soft)]"
              href={enlaceConstanciaFlota({})}
              target="_blank"
              rel="noreferrer"
            >
              Constancia PDF
            </a>
            <DescriptorAyuda clave="constanciaPdf" alineacion="right" />
            <a
              className="inline-flex items-center rounded-md border border-[color:var(--di-border)] px-3 py-2 text-xs font-medium hover:bg-[color:var(--di-accent-soft)]"
              href={enlaceExporte({ frente: "flota360" })}
              download
            >
              Exportar sábana 360° (.xlsx)
            </a>
          </div>
        }
      />

      <BarraMonitores activa={vista} alertas={datos?.alertasPorFrente} onCambiar={(v) => cambiarVista(v)} />

      {!datos ? (
        <p role="status" className="text-sm text-[color:var(--di-text-secondary)]">Cargando monitores de la flota…</p>
      ) : (
        <div role="tabpanel">
          {datos.truncada && (
            <p className="mb-3 rounded-lg bg-amber-50 px-3 py-2 text-xs text-amber-900" role="note">
              Se muestran métricas sobre las primeras {datos.evaluadas.toLocaleString("es-CO")} placas de tu flota.
            </p>
          )}
          {vista === "gerencial" && (
            <VistaGerencial datos={datos} onIrVista={cambiarVista} onFiltrarMes={filtrarPorMes} />
          )}
          {vista === "flota360" && (
            <VistaFlota360
              puedeGestionar={puedeGestionar}
              monitores={datos}
              filtroInicial={filtroDoc}
              mesInicial={filtroMes}
              onLimpiarMes={() => setFiltroMes("")}
              onMutado={recargar}
            />
          )}
          {vista === "soat" && (
            <VistaMonitorDocumento tipo="soat" monitores={datos} puedeGestionar={puedeGestionar} onMutado={recargar} />
          )}
          {vista === "rtm" && (
            <VistaMonitorDocumento tipo="rtm" monitores={datos} puedeGestionar={puedeGestionar} onMutado={recargar} />
          )}
          {vista === "impuestos" && (
            <VistaMonitorImpuestos monitores={datos} puedeGestionar={puedeGestionar} onMutado={recargar} />
          )}
          {vista === "multas" && (
            <VistaMonitorMultas monitores={datos} puedeGestionar={puedeGestionar} onMutado={recargar} />
          )}
        </div>
      )}
      <InformePendientesModal open={informeAbierto} onClose={() => setInformeAbierto(false)} />
    </div>
  );
}
