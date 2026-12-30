"use client";

import { useRef, useState } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { Modal } from "@/components/atom/Modal";
import {
  createVehicleTariffClass,
  mensajeErrorClasesTarifario,
  patchVehicleTariffClass,
  type VehicleTariffClass,
} from "@/lib/api/admin-plataforma-clases-tarifario";
import {
  CODIGOS_PROHIBIDOS,
  FIELD_ERROR_CLS,
  INPUT_CLS,
  INPUT_ERROR_CLS,
  LABEL_CLS,
  normalizarCodigo,
} from "./clases-tarifario-ui";

export function ClaseFormModal({
  clase,
  onClose,
  onSaved,
}: {
  clase?: VehicleTariffClass;
  onClose: () => void;
  onSaved: () => void;
}) {
  const edicion = Boolean(clase);
  const [codigo, setCodigo] = useState(clase?.code ?? "");
  const [nombre, setNombre] = useState(clase?.name ?? "");
  const [activa, setActiva] = useState(clase?.isActive ?? true);
  const [errores, setErrores] = useState<{ codigo?: string; nombre?: string }>({});
  const [general, setGeneral] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const codigoRef = useRef<HTMLInputElement>(null);
  const nombreRef = useRef<HTMLInputElement>(null);

  async function guardar(e: React.FormEvent) {
    e.preventDefault();
    const code = normalizarCodigo(codigo);
    const name = nombre.trim();
    const nuevos: { codigo?: string; nombre?: string } = {};
    if (!edicion) {
      if (!code) nuevos.codigo = "El código es obligatorio.";
      else if (/\s/.test(codigo.trim())) nuevos.codigo = "El código va en mayúsculas y sin espacios.";
      else if (CODIGOS_PROHIBIDOS.has(code)) {
        nuevos.codigo = "No uses CAR, MOTORCYCLE ni TRAILER como clase de tarifario.";
      } else if (code.length > 40) nuevos.codigo = "El código admite máximo 40 caracteres.";
    }
    if (!name) nuevos.nombre = "El nombre es obligatorio.";
    else if (name.length > 80) nuevos.nombre = "El nombre admite máximo 80 caracteres.";
    setErrores(nuevos);
    setGeneral(null);
    if (nuevos.codigo || nuevos.nombre) {
      (nuevos.codigo ? codigoRef : nombreRef).current?.focus();
      return;
    }
    setBusy(true);
    try {
      if (clase) {
        await patchVehicleTariffClass(clase.id, { name, isActive: activa });
      } else {
        await createVehicleTariffClass({ code, name, isActive: activa });
      }
      onSaved();
    } catch (err) {
      setGeneral(mensajeErrorClasesTarifario(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Modal
      open
      onClose={onClose}
      busy={busy}
      title={edicion ? "Editar clase" : "Nueva clase"}
      size="md"
      footer={
        <div className="flex justify-end gap-2">
          <Button variant="secondary" onClick={onClose} disabled={busy}>
            Cancelar
          </Button>
          <Button type="submit" form="clase-tarifario-form" variant="primary" cargando={busy}>
            Guardar
          </Button>
        </div>
      }
    >
      <form id="clase-tarifario-form" onSubmit={(e) => void guardar(e)} noValidate className="flex flex-col gap-4">
        {general && <InlineAlert tone="error">{general}</InlineAlert>}
        <div>
          <label htmlFor="clase-codigo" className={LABEL_CLS}>
            Código
          </label>
          <input
            id="clase-codigo"
            ref={codigoRef}
            value={codigo}
            onChange={(e) => setCodigo(e.target.value)}
            maxLength={40}
            readOnly={edicion}
            aria-invalid={Boolean(errores.codigo)}
            aria-describedby={errores.codigo ? "clase-codigo-error" : undefined}
            className={`${INPUT_CLS} ${errores.codigo ? INPUT_ERROR_CLS : ""}`}
          />
          {errores.codigo && (
            <p id="clase-codigo-error" role="alert" className={FIELD_ERROR_CLS}>
              {errores.codigo}
            </p>
          )}
        </div>
        <div>
          <label htmlFor="clase-nombre" className={LABEL_CLS}>
            Nombre
          </label>
          <input
            id="clase-nombre"
            ref={nombreRef}
            value={nombre}
            onChange={(e) => setNombre(e.target.value)}
            maxLength={80}
            aria-invalid={Boolean(errores.nombre)}
            aria-describedby={errores.nombre ? "clase-nombre-error" : undefined}
            className={`${INPUT_CLS} ${errores.nombre ? INPUT_ERROR_CLS : ""}`}
          />
          {errores.nombre && (
            <p id="clase-nombre-error" role="alert" className={FIELD_ERROR_CLS}>
              {errores.nombre}
            </p>
          )}
        </div>
        <label className="flex items-center gap-2 text-sm text-flit-primary">
          <input
            type="checkbox"
            checked={activa}
            onChange={(e) => setActiva(e.target.checked)}
            className="h-4 w-4 accent-[color:var(--color-flit-brand)]"
          />
          Activa
        </label>
      </form>
    </Modal>
  );
}
