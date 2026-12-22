"use client";

import { useEffect, useState } from "react";
import { BarraProgreso } from "@flit/ui/BarraProgreso";
import { Button } from "@flit/ui/Button";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { Modal } from "@flit/ui/Modal";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { DescriptorAyuda } from "@/components/ui/DescriptorAyuda";
import { pesos } from "@/lib/flota/pilares";
import {
  cargarAgregadosPilares,
  cargarImpuestosPlaca,
  type DepartamentoImpuestoAgregado,
  type ImpuestoDetalladoPlaca,
} from "@/lib/flota/oleada3";

/** Concentración por departamento + Modal desplegable de períodos tributarios por placa (§2.5, §3.5). */
export function PanelAgregadosImpuestos({
  placaDetalle = null,
  onCerrarDetalle,
}: {
  placaDetalle?: string | null;
  onCerrarDetalle?: () => void;
}) {
  const [departamentos, setDepartamentos] = useState<DepartamentoImpuestoAgregado[] | null>(null);
  const [detalle, setDetalle] = useState<{ placa: string; datos: ImpuestoDetalladoPlaca | null } | null>(null);

  useEffect(() => {
    const control = new AbortController();
    cargarAgregadosPilares(control.signal)
      .then((d) => setDepartamentos(d.porDepartamento))
      .catch(() => setDepartamentos([]));
    return () => control.abort();
  }, []);

  useEffect(() => {
    if (!placaDetalle) return;
    const control = new AbortController();
    const p = placaDetalle;
    cargarImpuestosPlaca(p, control.signal)
      .then((datos) => setDetalle({ placa: p, datos }))
      .catch(() => {
        if (!control.signal.aborted) setDetalle({ placa: p, datos: null });
      });
    return () => control.abort();
  }, [placaDetalle]);

  const imp = placaDetalle && detalle?.placa === placaDetalle ? detalle.datos : undefined;
  const max = Math.max(...(departamentos ?? []).map((d) => d.placas), 1);

  return (
    <>
      <section aria-label="Concentración tributaria por departamento" className="rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
        <div className="mb-3 flex items-center gap-2">
          <h3 className="text-sm font-semibold">Concentración por departamento / jurisdicción</h3>
          <DescriptorAyuda clave="impuestosEstado" />
        </div>
        {departamentos === null ? (
          <p className="text-xs text-[color:var(--di-text-secondary)]">Cargando concentración por departamento…</p>
        ) : departamentos.length === 0 ? (
          <EstadoVacio
            titulo="Sin datos de concentración por departamento"
            mensaje="Cuando Impuestos reporte placas liquidadas con departamento para tu flota, verás aquí la distribución por gobernación."
            nivelTitulo={4}
          />
        ) : (
          <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
            {departamentos.map((d) => (
              <div key={d.departamento} className="flex flex-col gap-1.5 rounded-[9px] border border-[color:var(--di-divider)] bg-[var(--di-surface)] p-3 text-xs">
                <div className="flex items-center justify-between gap-2">
                  <span className="font-semibold">{d.departamento}</span>
                  <span className="tabular-nums text-[color:var(--di-text-secondary)]">
                    {d.placas} placas · {d.conDeuda} en mora
                  </span>
                </div>
                <BarraProgreso etiqueta={d.departamento} valor={d.placas} maximo={max} />
                {d.total > 0 && <p className="text-right font-semibold tabular-nums">{pesos(d.total)}</p>}
              </div>
            ))}
          </div>
        )}
      </section>

      {placaDetalle && (
        <Modal
          open
          onClose={() => onCerrarDetalle?.()}
          title={`Períodos de Impuesto Vehicular · ${placaDetalle}`}
          description="Consolidado de vigencias pagadas y pendientes reportadas por la entidad recaudadora."
          size="md"
          footer={<div className="flex justify-end"><Button variant="ghost" onClick={() => onCerrarDetalle?.()}>Cerrar</Button></div>}
        >
          {imp === undefined ? (
            <p className="text-sm">Cargando períodos tributarios…</p>
          ) : !imp || !imp.disponible ? (
            <EstadoVacio
              titulo="Sin liquidación detallada disponible"
              mensaje="No se registran períodos tributarios para esta placa todavía."
              nivelTitulo={4}
            />
          ) : (
            <div className="flex flex-col gap-4 text-xs">
              <dl className="grid grid-cols-2 gap-3 rounded-[9px] border border-[color:var(--di-divider)] bg-[var(--di-surface)] p-3 sm:grid-cols-4">
                <div>
                  <dt className="text-[color:var(--di-text-tertiary)]">Situación</dt>
                  <dd className="mt-1"><StatusBadge tone={imp.situacion === "COACTIVO" ? "danger" : imp.conDeuda ? "warning" : "success"} label={imp.situacion ?? "—"} /></dd>
                </div>
                <div>
                  <dt className="text-[color:var(--di-text-tertiary)]">Departamento</dt>
                  <dd className="mt-1 font-semibold">{imp.departamentoNombre ?? imp.departamentoCodigo ?? "—"}</dd>
                </div>
                <div>
                  <dt className="text-[color:var(--di-text-tertiary)]">Total pendiente</dt>
                  <dd className="mt-1 font-semibold tabular-nums">{imp.totalAPagar != null ? pesos(imp.totalAPagar) : "$0"}</dd>
                </div>
                <div>
                  <dt className="text-[color:var(--di-text-tertiary)]">Última consulta</dt>
                  <dd className="mt-1 tabular-nums">{imp.consultadoEn ? imp.consultadoEn.slice(0, 10) : "—"}</dd>
                </div>
              </dl>

              {(imp.periodos?.length ?? 0) === 0 ? (
                <p className="text-[color:var(--di-text-secondary)]">Sin desglose individual por vigencia reportado por la fuente.</p>
              ) : (
                <table className="w-full text-left text-xs">
                  <thead>
                    <tr className="border-b border-[color:var(--di-divider)] text-[color:var(--di-text-tertiary)]">
                      <th className="py-2 pr-2">Vigencia</th>
                      <th className="py-2 pr-2">Estado</th>
                      <th className="py-2 pr-2">Proceso fiscal</th>
                      <th className="py-2 text-right">Valor</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-[color:var(--di-divider)]">
                    {imp.periodos!.map((per) => (
                      <tr key={per.vigencia}>
                        <td className="py-2 pr-2 font-semibold tabular-nums">{per.vigencia}</td>
                        <td className="py-2 pr-2">
                          <StatusBadge
                            tone={per.estado === "PAGADA" || per.estado === "SIN_OBLIGACION" ? "success" : per.conProcesoFiscal ? "danger" : "warning"}
                            label={per.estado}
                          />
                        </td>
                        <td className="py-2 pr-2">{per.conProcesoFiscal ? <StatusBadge tone="danger" label="Coactivo" /> : "No"}</td>
                        <td className="py-2 text-right font-semibold tabular-nums">{per.valor != null ? pesos(per.valor) : "—"}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </div>
          )}
        </Modal>
      )}
    </>
  );
}
