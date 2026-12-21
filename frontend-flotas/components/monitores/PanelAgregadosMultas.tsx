"use client";

import { useEffect, useState } from "react";
import { Button } from "@flit/ui/Button";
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
  const [secretarias, setSecretarias] = useState<SecretariaAgregado[]>([]);
  const [detalle, setDetalle] = useState<{ placa: string; filas: MultaDetallada[] } | null>(null);
  const [vivo, setVivo] = useState<DetalleComparendoVivoResponse | null>(null);
  const [cargandoVivo, setCargandoVivo] = useState<string | null>(null);

  useEffect(() => {
    const control = new AbortController();
    cargarAgregadosPilares(control.signal)
      .then((d) => setSecretarias(d.topSecretarias))
      .catch(() => undefined);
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
      {secretarias.length > 0 && (
        <section aria-label="Top 12 Secretarías de Tránsito" className="rounded-2xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
          <div className="mb-3 flex items-center gap-2">
            <h3 className="text-sm font-semibold">Top 12 Secretarías de Tránsito</h3>
            <DescriptorAyuda clave="multasExposicion" />
          </div>
          <div className="grid gap-2 sm:grid-cols-2 lg:grid-cols-3">
            {secretarias.map((s) => (
              <div key={s.secretaria} className="rounded-xl border border-[color:var(--di-divider)] bg-[var(--di-surface)] p-3 text-xs">
                <p className="truncate font-semibold" title={s.secretaria}>{s.secretaria}</p>
                <p className="mt-1 text-[color:var(--di-text-secondary)]">
                  {s.comparendos} multas · {s.placas} placas{s.coactivo > 0 ? ` · ${s.coactivo} coactivo` : ""}
                </p>
                <p className="mt-1 font-bold tabular-nums">{pesos(s.valor)}</p>
              </div>
            ))}
          </div>
        </section>
      )}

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
                    <th className="py-2 pr-2">Comparendo</th>
                    <th className="py-2 pr-2">Secretaría</th>
                    <th className="py-2 pr-2">Modalidad</th>
                    <th className="py-2 pr-2 text-right">Valor</th>
                    <th className="py-2 text-right">Detalle en vivo</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-[color:var(--di-divider)]">
                  {multas.map((m) => (
                    <tr key={m.numero}>
                      <td className="py-2 pr-2">
                        <div className="font-mono font-semibold">{m.numero}</div>
                        <div className="text-[11px] text-[color:var(--di-text-tertiary)]">
                          {m.fecha} · {m.codigoInfraccion ?? "—"} {m.fotodeteccion ? "· Cámara" : ""}
                        </div>
                      </td>
                      <td className="py-2 pr-2">{m.organismoTransito ?? "—"}</td>
                      <td className="py-2 pr-2">
                        <div className="flex flex-wrap gap-1">
                          <StatusBadge tone={m.coactivo ? "danger" : "warning"} label={m.modalidadCobro} />
                          {m.saldoCero && <StatusBadge tone="success" label="Saldo $0" />}
                        </div>
                      </td>
                      <td className="py-2 pr-2 text-right font-semibold tabular-nums">{pesos(m.valor)}</td>
                      <td className="py-2 text-right">
                        <Button
                          size="sm"
                          variant="ghost"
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
