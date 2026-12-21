"use client";

import { useState } from "react";
import { Button } from "@flit/ui/Button";
import { VehicleLoader } from "@flit/ui/Loader";
import { Modal } from "@flit/ui/Modal";
import { ZonaArrastre } from "@flit/ui/ZonaArrastre";
import { useToast } from "@/components/Toast";
import {
  ECONTRATO_AYUDA,
  ECONTRATO_CARGADO,
  ECONTRATO_EXTENSIONES,
  ECONTRATO_MAX_BYTES,
  ECONTRATO_VACIO,
  errorDelArchivo,
} from "@/lib/habilitaciones/econtrato";
import type { HabilitacionesRepositorio } from "@/lib/habilitaciones/repositorio";
import type { Habilitacion } from "@/lib/habilitaciones/tipos";

/** Agregar o reemplazar el econtrato de una habilitación ya creada (HU #15182). */
export function ModalEcontrato({
  habilitacion,
  repo,
  onCerrar,
  onCargado,
}: {
  habilitacion: Habilitacion;
  repo: HabilitacionesRepositorio;
  onCerrar: () => void;
  onCargado: (actualizada: Habilitacion) => void;
}) {
  const avisar = useToast().show;
  const [archivo, setArchivo] = useState<File | null>(null);
  const [error, setError] = useState<string | undefined>(undefined);
  const [enviando, setEnviando] = useState(false);
  const reemplaza = Boolean(habilitacion.tieneEcontrato);

  const elegir = (nuevo: File | null) => {
    if (nuevo && nuevo.size === 0) {
      setError(ECONTRATO_VACIO);
      return;
    }
    setError(undefined);
    setArchivo(nuevo);
  };

  const cargar = async () => {
    if (!archivo) {
      setError("Elige el PDF del econtrato.");
      return;
    }
    setEnviando(true);
    setError(undefined);
    try {
      const actualizada = await repo.agregarEcontrato(habilitacion.id, archivo);
      avisar(actualizada.mensaje ?? ECONTRATO_CARGADO);
      onCargado(actualizada);
    } catch (err) {
      setError(errorDelArchivo(err));
      setEnviando(false);
    }
  };

  return (
    <Modal
      open
      onClose={onCerrar}
      title={reemplaza ? "Reemplazar econtrato" : "Agregar econtrato"}
      description={`${habilitacion.cliente} · ${habilitacion.servicioNombre}`}
      icono="documento"
      busy={enviando}
      closeOnBackdrop={false}
      footer={
        <div className="flex flex-wrap justify-end gap-3">
          <Button variant="secondary" onClick={onCerrar} disabled={enviando}>
            Cancelar
          </Button>
          <Button onClick={() => void cargar()} cargando={enviando}>
            Cargar econtrato
          </Button>
        </div>
      }
    >
      <div className="flex flex-col gap-3">
        {reemplaza ? (
          <p className="break-all text-sm text-[color:var(--di-text-secondary)]">
            El archivo nuevo reemplaza a «{habilitacion.econtratoNombre}».
          </p>
        ) : null}
        {enviando ? (
          <VehicleLoader label="Subiendo el econtrato…" />
        ) : (
          <ZonaArrastre
            etiqueta="Econtrato en PDF"
            aceptar={ECONTRATO_EXTENSIONES}
            maxBytes={ECONTRATO_MAX_BYTES}
            ayuda={ECONTRATO_AYUDA}
            archivo={archivo}
            onArchivo={elegir}
            error={error}
          />
        )}
      </div>
    </Modal>
  );
}
