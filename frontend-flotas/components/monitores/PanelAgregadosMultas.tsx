"use client";

import { useEffect, useState } from "react";
import { Button } from "@flit/ui/Button";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { Modal } from "@flit/ui/Modal";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { DescriptorAyuda } from "@/components/ui/DescriptorAyuda";
import { pesos } from "@/lib/flota/pilares";
import {
  cargarAgregadosPilares, cargarDetalleComparendoVivo, cargarMultasPlaca,
  type DetalleComparendoVivoResponse, type MultaDetallada, type SecretariaAgregado,
} from "@/lib/flota/oleada3";

/** Top 12 Secretarías de Tránsito + modal de detalle por placa con modalidad, saldo $0 y consulta PII en vivo (Oleada 3). */
export function PanelAgregadosMultas({ placaDetalle, onCerrarDetalle }: { placaDetalle: string | null; onCerrarDetalle: () => void }) {
  const [secretarias, setSecretarias] = useState<SecretariaAgregado[] | null>(null);
  const [detalle, setDetalle] = useState<{ placa: string; filas: MultaDetallada[] } | null>(null);
  const [vivo, setVivo] = useState<DetalleComparendoVivoResponse | null>(null);
  const [cargandoVivo, setCargandoVivo] = useState<string | null>(null);

  useEffect(() => {
    const control = new AbortController();
    cargarAgregadosPilares(control.signal)
      .then((d) => setSecretarias(d.topSecretarias))
      .catch(() => setSecretarias([]));
    return () => control.abort();
  }, []);

  useEffect(() => {
    if (!placaDetalle) return;
    const control = new AbortController();
    const placa = placaDetalle;
    cargarMultasPlaca(placa, control.signal)
      .then((d) => setDetalle({ placa, filas: d.filas }))
      .catch(() => {
        if (!control.signal.aborted) setDetalle({ placa, filas: [] });
      });
    return () => control.abort();
  }, [placaDetalle]);

  const multas = placaDetalle && detalle?.placa === placaDetalle ? detalle.filas : null;

  const consultarVivo = async (numero: string, placa: string) => {
    setCargandoVivo(numero);
    try {
      setVivo(await cargarDetalleComparendoVivo(numero, placa));
    } finally {
      setCargandoVivo(null);
    }
  };

  return (
    <>
      <section aria-label="Top 12 Secretarías de Tránsito" className="rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
        <div className="mb-3 flex items-center gap-2">
          <h3 className="text-sm font-semibold">Top 12 Secretarías de Tránsito</h3>
          <DescriptorAyuda clave="multasExposicion" />
        </div>
        {secretarias === null ? (
          <p className="text-xs text-[color:var(--di-text-secondary)]">Cargando concentración por secretaría…</p>
        ) : secretarias.length === 0 ? (
          <EstadoVacio
            titulo="Sin secretarías reportadas aún"
            mensaje="Cuando Comparendos reporte comparendos activos con organismo de tránsito para tu flota, verás aquí el ranking Top 12."
            nivelTitulo={4}
          />
        ) : (
          <div className="grid gap-2.5 sm:grid-cols-2 lg:grid-cols-3">
            {secretarias.map((s) => (
              <div key={s.secretaria} className="rounded-[9px] border border-[color:var(--di-divider)] bg-[var(--di-surface)] p-3 text-xs">
                <p className="truncate font-semibold" title={s.secretaria}>{s.secretaria}</p>
                <p className="mt-1 text-[color:var(--di-text-secondary)]">
                  {s.comparendos} multas · {s.placas} placas{s.coactivo > 0 ? ` · ${s.coactivo} coactivo` : ""}
                </p>
                <p className="mt-1 font-bold tabular-nums">{pesos(s.valor)}</p>
              </div>
            ))}
          </div>
        )}
      </section>

      {placaDetalle && (
        <Modal
          open
          onClose={onCerrarDetalle}
          title={`Detalle de multas · ${placaDetalle}`}
          description="Modalidad de cobro, secretaría, saldo cero y consulta en vivo de la persona asociada (sin persistir en Flotas)."
          size="lg"
          footer={<div className="flex justify-end"><Button variant="ghost" onClick={onCerrarDetalle}>Cerrar</Button></div>}
        >
          {!multas ? (
            <p className="text-sm">Cargando multas…</p>
          ) : multas.length === 0 ? (
            <p className="text-sm text-[color:var(--di-text-secondary)]">Sin comparendos detallados reportados por Comparendos para esta placa.</p>
          ) : (
            <div className="max-h-96 overflow-y-auto">
              <table className="w-full text-left text-xs">
                <thead>
                  <tr className="border-b border-[color:var(--di-divider)] text-[color:var(--di-text-tertiary)]">
                    <th className="py-2 pr-2">Comparendo / Infracción</th>
                    <th className="py-2 pr-2">Fechas (Imp. / Notif.)</th>
                    <th className="py-2 pr-2">Secretaría / Lugar</th>
                    <th className="py-2 pr-2">Estado / Modalidad</th>
                    <th className="py-2 pr-2 text-right">Valor</th>
                    <th className="py-2 text-right">Acciones</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-[color:var(--di-divider)]">
                  {multas.map((m) => (
                    <tr key={m.numero}>
                      <td className="py-2 pr-2">
                        <div className="font-mono font-semibold">{m.numero}</div>
                        <div className="text-[11px] font-medium">{m.codigoInfraccion ?? "Sin código"}</div>
                        {m.descripcion && <div className="max-w-[14rem] text-[11px] text-[color:var(--di-text-tertiary)]">{m.descripcion}</div>}
                      </td>
                      <td className="py-2 pr-2 tabular-nums">
                        <div>Imp: {m.fecha}</div>
                        <div className="text-[11px] text-[color:var(--di-text-tertiary)]">Notif: {m.fechaNotificacion ?? "—"}</div>
                      </td>
                      <td className="py-2 pr-2">
                        <div>{m.organismoTransito ?? "—"}</div>
                        <div className="mt-0.5 flex flex-wrap items-center gap-1">
                          <StatusBadge tone={m.fotodeteccion ? "warning" : "neutral"} label={m.fotodeteccion ? "Fotomulta" : "En vía"} />
                          {m.direccionInfraccion && <span className="max-w-[12rem] truncate text-[11px] text-[color:var(--di-text-tertiary)]" title={m.direccionInfraccion}>{m.direccionInfraccion}</span>}
                        </div>
                      </td>
                      <td className="py-2 pr-2">
                        <div className="flex flex-wrap gap-1">
                          <StatusBadge tone={m.coactivo ? "danger" : m.pendiente ? "warning" : "success"} label={m.situacion} />
                          <StatusBadge tone="neutral" label={m.modalidadCobro} />
                          {m.saldoCero && <StatusBadge tone="success" label="Saldo $0" />}
                        </div>
                      </td>
                      <td className="py-2 pr-2 text-right font-semibold tabular-nums">{pesos(m.valor)}</td>
                      <td className="py-2 text-right">
                        <Button
                          size="sm"
                          variant="secondary"
                          cargando={cargandoVivo === m.numero}
                          onClick={() => void consultarVivo(m.numero, m.placa)}
                        >
                          Ver en vivo
                        </Button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </Modal>
      )}

      {vivo && (
        <Modal
          open
          onClose={() => setVivo(null)}
          title="Detalle en vivo del comparendo (Ley 1581)"
          description="Consulta al vuelo directamente contra Comparendos; estos datos no se almacenan en la base de Flotas."
          size="md"
          footer={<div className="flex justify-end"><Button onClick={() => setVivo(null)}>Cerrar</Button></div>}
        >
          {!vivo.encontrado || !vivo.comparendo ? (
            <p className="text-sm">No se encontró información adicional en vivo para este comparendo.</p>
          ) : (
            <dl className="grid gap-3 text-xs sm:grid-cols-2">
              <div><dt className="text-[color:var(--di-text-tertiary)]">Comparendo</dt><dd className="font-mono font-semibold">{vivo.comparendo.numero}</dd></div>
              <div><dt className="text-[color:var(--di-text-tertiary)]">Secretaría</dt><dd className="font-medium">{vivo.comparendo.organismoTransito ?? "—"}</dd></div>
              <div><dt className="text-[color:var(--di-text-tertiary)]">Persona asociada</dt><dd className="font-semibold">{vivo.persona?.nombre ?? "No reportada"}</dd></div>
              <div><dt className="text-[color:var(--di-text-tertiary)]">Documento</dt><dd className="font-mono">{vivo.persona?.numeroDocumento ? `${vivo.persona.tipoDocumento ?? ""} ${vivo.persona.numeroDocumento}`.trim() : "—"}</dd></div>
              <div className="sm:col-span-2"><dt className="text-[color:var(--di-text-tertiary)]">Dirección de infracción</dt><dd>{vivo.direccionInfraccion ?? "—"}</dd></div>
            </dl>
          )}
        </Modal>
      )}
    </>
  );
}
