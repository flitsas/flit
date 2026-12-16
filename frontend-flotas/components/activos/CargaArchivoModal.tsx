"use client";

import { useState } from "react";
import { Button } from "@flit/ui/Button";
import { Modal } from "@flit/ui/Modal";
import { useToast } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import { leerTabla } from "@/lib/flota/csv";

export interface Lectura<F> { filas: F[]; avisos: string[] }

/** Modal genérico de carga por CSV/TXT: lee el archivo, muestra qué entendió y lo envía por lotes. */
export function CargaArchivoModal<F>({
  open, onClose, onHecho, titulo, descripcion, leer, enviar, mensaje, extra,
}: {
  open: boolean; onClose: () => void; onHecho: () => void; titulo: string; descripcion: string;
  leer: (tabla: string[][]) => Lectura<F>;
  enviar: (filas: F[]) => Promise<string>;
  mensaje?: string;
  extra?: React.ReactNode;
}) {
  const toast = useToast();
  const [lectura, setLectura] = useState<Lectura<F> | null>(null);
  const [archivo, setArchivo] = useState("");
  const [enviando, setEnviando] = useState(false);

  const cerrar = () => { if (!enviando) { setLectura(null); setArchivo(""); onClose(); } };
  const elegir = async (f: File | undefined) => {
    if (!f) return;
    setArchivo(f.name);
    setLectura(leer(leerTabla(await f.text())));
  };
  const hacer = async () => {
    if (!lectura) return;
    setEnviando(true);
    try {
      toast.show(await enviar(lectura.filas));
      setLectura(null); setArchivo("");
      onHecho(); onClose();
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudo cargar el archivo.", "error");
    } finally {
      setEnviando(false);
    }
  };

  return (
    <Modal
      open={open} onClose={cerrar} title={titulo} description={descripcion} size="lg" busy={enviando}
      footer={
        <div className="flex justify-end gap-2">
          <Button variant="ghost" onClick={cerrar} disabled={enviando}>Cancelar</Button>
          <Button onClick={() => void hacer()} cargando={enviando} disabled={!lectura || lectura.filas.length === 0}>
            {lectura?.filas.length ? `Cargar ${lectura.filas.length.toLocaleString("es-CO")} filas` : "Cargar"}
          </Button>
        </div>
      }
    >
      <div className="flex flex-col gap-3">
        {extra}
        <input type="file" accept=".csv,.txt,text/csv,text/plain" aria-label="Archivo" onChange={(e) => void elegir(e.target.files?.[0])} />
        {mensaje && <p className="text-xs text-[color:var(--di-text-tertiary)]">{mensaje}</p>}
        {lectura && (
          <ul className="list-disc pl-5 text-sm" aria-live="polite">
            <li>{archivo}: {lectura.filas.length.toLocaleString("es-CO")} filas con datos.</li>
            {lectura.avisos.map((a) => <li key={a}>{a}</li>)}
          </ul>
        )}
      </div>
    </Modal>
  );
}
