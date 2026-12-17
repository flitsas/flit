"use client";

import { useState } from "react";
import { Button } from "@flit/ui/Button";
import { Modal } from "@flit/ui/Modal";
import { useToast } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import { editarVencimientos, type VehiculoFlota } from "@/lib/flota/api";

/** Corrige las fechas de un vehículo. Aquí una fecha vacía sí borra la que había. */
export function EditarVencimientosModal({ vehiculo, onClose, onHecho }: { vehiculo: VehiculoFlota | null; onClose: () => void; onHecho: () => void }) {
  // Un formulario por vehículo: su estado nace de las fechas actuales y se descarta al cerrar.
  return vehiculo ? <FormularioFechas key={vehiculo.id} vehiculo={vehiculo} onClose={onClose} onHecho={onHecho} /> : null;
}

function FormularioFechas({ vehiculo, onClose, onHecho }: { vehiculo: VehiculoFlota; onClose: () => void; onHecho: () => void }) {
  const toast = useToast();
  const [soat, setSoat] = useState(vehiculo.soatVence ?? "");
  const [rtm, setRtm] = useState(vehiculo.rtmVence ?? "");
  const [enviando, setEnviando] = useState(false);

  const guardar = async () => {
    setEnviando(true);
    try {
      await editarVencimientos(vehiculo.id, soat || null, rtm || null);
      toast.show(`Vencimientos de ${vehiculo.placa} actualizados.`);
      onHecho();
      onClose();
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudieron guardar las fechas.", "error");
    } finally {
      setEnviando(false);
    }
  };

  const campo = "min-h-11 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] px-3 text-sm";
  return (
    <Modal
      open
      onClose={() => { if (!enviando) onClose(); }}
      title={`Vencimientos de ${vehiculo.placa}`}
      size="sm"
      busy={enviando}
      footer={
        <div className="flex justify-end gap-2">
          <Button variant="ghost" onClick={onClose} disabled={enviando}>Cancelar</Button>
          <Button onClick={() => void guardar()} cargando={enviando}>Guardar</Button>
        </div>
      }
    >
      <div className="flex flex-col gap-3">
        <label className="flex flex-col gap-1 text-sm">SOAT vence<input type="date" value={soat} min="2000-01-01" max="2100-12-31" onChange={(e) => setSoat(e.target.value)} className={campo} /></label>
        <label className="flex flex-col gap-1 text-sm">Revisión técnico-mecánica vence<input type="date" value={rtm} min="2000-01-01" max="2100-12-31" onChange={(e) => setRtm(e.target.value)} className={campo} /></label>
        <p className="text-xs text-[color:var(--di-text-tertiary)]">Dejar una fecha vacía la borra.</p>
      </div>
    </Modal>
  );
}
