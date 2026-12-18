"use client";

import { useState } from "react";
import { Button } from "@flit/ui/Button";
import { Modal } from "@flit/ui/Modal";
import { useToast } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import { agregarPlacas } from "@/lib/flota/api";
import { leerArchivoComoTexto } from "@/lib/flota/archivos";
import { LOTE_PLACAS, leerPlacas } from "@/lib/flota/placas";

/** Alta de placas por texto pegado o archivo .txt/.csv/.xlsx. Se envían en lotes de 4.000; el servidor admite 5.000 por solicitud. */
export function AgregarPlacasModal({ open, onClose, onHecho }: { open: boolean; onClose: () => void; onHecho: () => void }) {
  const toast = useToast();
  const [texto, setTexto] = useState("");
  const [enviando, setEnviando] = useState(false);
  const leidas = leerPlacas(texto);

  const cerrar = () => { if (!enviando) { setTexto(""); onClose(); } };

  const leerArchivo = async (archivo: File | undefined) => {
    if (!archivo) return;
    try {
      const contenido = await leerArchivoComoTexto(archivo);
      setTexto((previo) => (previo ? `${previo}\n${contenido}` : contenido));
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudo leer el archivo.", "error");
    }
  };

  const enviar = async () => {
    setEnviando(true);
    try {
      let nuevas = 0;
      for (let i = 0; i < leidas.placas.length; i += LOTE_PLACAS) {
        nuevas += (await agregarPlacas(leidas.placas.slice(i, i + LOTE_PLACAS))).nuevas;
      }
      toast.show(nuevas === 0 ? "Todas las placas ya estaban en la flota." : `Se agregaron ${nuevas.toLocaleString("es-CO")} placas a la flota.`);
      setTexto("");
      onHecho();
      onClose();
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudieron agregar las placas.", "error");
    } finally {
      setEnviando(false);
    }
  };

  return (
    <Modal
      open={open}
      onClose={cerrar}
      title="Agregar placas"
      description="Pega las placas separadas por espacios, comas o saltos de línea, o sube un archivo de texto o CSV."
      size="lg"
      busy={enviando}
      footer={
        <div className="flex justify-end gap-2">
          <Button variant="ghost" onClick={cerrar} disabled={enviando}>Cancelar</Button>
          <Button onClick={() => void enviar()} cargando={enviando} disabled={leidas.placas.length === 0}>
            {leidas.placas.length > 0 ? `Agregar ${leidas.placas.length.toLocaleString("es-CO")} placas` : "Agregar"}
          </Button>
        </div>
      }
    >
      <div className="flex flex-col gap-3">
        <textarea
          value={texto}
          onChange={(e) => setTexto(e.target.value)}
          rows={7}
          aria-label="Placas"
          placeholder="ABC123, DEF456 …"
          className="w-full rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-3 font-mono text-sm"
        />
        <input type="file" accept=".txt,.csv,.xlsx,text/plain,text/csv" aria-label="Archivo de placas" onChange={(e) => void leerArchivo(e.target.files?.[0])} />
        <p className="text-sm" aria-live="polite">
          {leidas.placas.length.toLocaleString("es-CO")} placas válidas
          {leidas.repetidas > 0 && ` · ${leidas.repetidas} repetidas`}
          {leidas.descartes.length > 0 && ` · no se leen como placa: ${leidas.descartes.slice(0, 8).join(", ")}${leidas.descartes.length > 8 ? "…" : ""}`}
        </p>
      </div>
    </Modal>
  );
}
