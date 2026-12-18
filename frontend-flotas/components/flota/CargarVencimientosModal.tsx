"use client";

import { useState } from "react";
import { Button } from "@flit/ui/Button";
import { Modal } from "@flit/ui/Modal";
import { useToast } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import { cargarVencimientosEnLotes } from "@/lib/flota/api";
import { leerArchivoComoTexto } from "@/lib/flota/archivos";
import { leerTabla } from "@/lib/flota/csv";
import { vencimientosDeTabla, type VencimientosLeidos } from "@/lib/flota/vencimientos";

/** Carga de vencimientos desde un CSV/TXT: reconoce las columnas por su título y avisa de lo que no pudo leer. */
export function CargarVencimientosModal({ open, onClose, onHecho }: { open: boolean; onClose: () => void; onHecho: () => void }) {
  const toast = useToast();
  const [leidos, setLeidos] = useState<VencimientosLeidos | null>(null);
  const [archivo, setArchivo] = useState("");
  const [agregar, setAgregar] = useState(true);
  const [enviando, setEnviando] = useState(false);

  const cerrar = () => { if (!enviando) { setLeidos(null); setArchivo(""); onClose(); } };

  const elegir = async (f: File | undefined) => {
    if (!f) return;
    setArchivo(f.name);
    try {
      setLeidos(vencimientosDeTabla(leerTabla(await leerArchivoComoTexto(f))));
    } catch (e) {
      setLeidos(null);
      toast.show(e instanceof ApiError ? e.message : "No se pudo leer el archivo.", "error");
    }
  };

  const enviar = async () => {
    if (!leidos) return;
    setEnviando(true);
    try {
      const r = await cargarVencimientosEnLotes(leidos.filas, agregar);
      toast.show(`Vencimientos actualizados en ${r.actualizados.toLocaleString("es-CO")} vehículos${r.agregados ? ` (${r.agregados} nuevos en la flota)` : ""}${r.fuera ? `; ${r.fuera} placas no están en la flota` : ""}.`);
      setLeidos(null);
      setArchivo("");
      onHecho();
      onClose();
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudieron cargar los vencimientos.", "error");
    } finally {
      setEnviando(false);
    }
  };

  return (
    <Modal
      open={open}
      onClose={cerrar}
      title="Cargar vencimientos"
      description="Sube un CSV con la placa y las fechas de vencimiento del SOAT y de la revisión técnico-mecánica. Una fecha vacía no borra la que ya estaba."
      size="lg"
      busy={enviando}
      footer={
        <div className="flex justify-end gap-2">
          <Button variant="ghost" onClick={cerrar} disabled={enviando}>Cancelar</Button>
          <Button onClick={() => void enviar()} cargando={enviando} disabled={!leidos || leidos.filas.length === 0}>
            {leidos?.filas.length ? `Cargar ${leidos.filas.length.toLocaleString("es-CO")} placas` : "Cargar"}
          </Button>
        </div>
      }
    >
      <div className="flex flex-col gap-3">
        <input type="file" accept=".csv,.txt,.xlsx,text/csv,text/plain" aria-label="Archivo de vencimientos" onChange={(e) => void elegir(e.target.files?.[0])} />
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={agregar} onChange={(e) => setAgregar(e.target.checked)} />
          Agregar a la flota las placas que aún no están
        </label>
        {leidos && (
          <ul className="list-disc pl-5 text-sm" aria-live="polite">
            <li>{archivo}: {leidos.filas.length.toLocaleString("es-CO")} placas con fecha.</li>
            <li>SOAT: {leidos.columnas.soat ?? "no se encontró la columna"} · Revisión: {leidos.columnas.rtm ?? "no se encontró la columna"}</li>
            {leidos.sinFecha > 0 && <li>{leidos.sinFecha} filas sin ninguna fecha se omiten.</li>}
            {leidos.fechasInvalidas > 0 && <li>{leidos.fechasInvalidas} celdas no son fechas reales y se descartan.</li>}
            {leidos.repetidas > 0 && <li>{leidos.repetidas} placas vienen repetidas: cuenta la última fecha.</li>}
          </ul>
        )}
      </div>
    </Modal>
  );
}
