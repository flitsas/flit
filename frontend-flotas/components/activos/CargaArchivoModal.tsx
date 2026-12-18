"use client";

import { useState } from "react";
import { Button } from "@flit/ui/Button";
import { Modal } from "@flit/ui/Modal";
import { useToast } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import { leerArchivoComoTexto } from "@/lib/flota/archivos";
import { leerTabla } from "@/lib/flota/csv";

export interface Lectura<F> {
  filas: F[];
  avisos: string[];
  columnas?: { etiqueta: string; valor: string | null }[];
}

/** Modal genérico de carga por CSV/TXT/XLSX: lee el archivo, muestra columnas detectadas y lo envía por lotes. */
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
  const [leyendo, setLeyendo] = useState(false);
  const [enviando, setEnviando] = useState(false);

  const cerrar = () => { if (!enviando && !leyendo) { setLectura(null); setArchivo(""); onClose(); } };
  const elegir = async (f: File | undefined) => {
    if (!f) return;
    setArchivo(f.name);
    setLeyendo(true);
    try {
      const texto = await leerArchivoComoTexto(f);
      setLectura(leer(leerTabla(texto)));
    } catch (e) {
      setLectura(null);
      toast.show(e instanceof ApiError ? e.message : "No se pudo leer el archivo.", "error");
    } finally {
      setLeyendo(false);
    }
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
      open={open} onClose={cerrar} title={titulo} description={descripcion} size="lg" busy={enviando || leyendo}
      footer={
        <div className="flex justify-end gap-2">
          <Button variant="ghost" onClick={cerrar} disabled={enviando || leyendo}>Cancelar</Button>
          <Button onClick={() => void hacer()} cargando={enviando} disabled={leyendo || !lectura || lectura.filas.length === 0}>
            {lectura?.filas.length ? `Cargar ${lectura.filas.length.toLocaleString("es-CO")} filas` : "Cargar"}
          </Button>
        </div>
      }
    >
      <div className="flex flex-col gap-3">
        {extra}
        <input
          type="file"
          accept=".csv,.txt,.xlsx,text/csv,text/plain,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
          aria-label="Archivo"
          onChange={(e) => void elegir(e.target.files?.[0])}
        />
        {leyendo && <p className="text-xs text-[color:var(--di-text-secondary)]">Leyendo archivo…</p>}
        {mensaje && <p className="text-xs text-[color:var(--di-text-tertiary)]">{mensaje}</p>}
        {lectura?.columnas && lectura.columnas.length > 0 && (
          <dl className="grid grid-cols-2 gap-2 rounded-xl border border-[color:var(--di-border)] bg-[var(--di-surface)] p-3 text-xs sm:grid-cols-3">
            {lectura.columnas.map((c) => (
              <div key={c.etiqueta}>
                <dt className="text-[color:var(--di-text-tertiary)]">{c.etiqueta}</dt>
                <dd className="font-semibold">{c.valor ?? "No detectada"}</dd>
              </div>
            ))}
          </dl>
        )}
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
