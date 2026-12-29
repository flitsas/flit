"use client";

import { useMemo, useRef, useState } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { Modal } from "@/components/atom/Modal";
import { SearchableSelect } from "@/components/atom/SearchableSelect";
import {
  mensajeErrorClasesTarifario,
  upsertRuntVehicleClassMaps,
  upsertTransitOfficeVehicleClassMaps,
  type VehicleTariffClass,
} from "@/lib/api/admin-plataforma-clases-tarifario";
import {
  AYUDA_NORMALIZACION,
  FIELD_ERROR_CLS,
  HINT_CLS,
  INPUT_CLS,
  INPUT_ERROR_CLS,
  LABEL_CLS,
} from "./clases-tarifario-ui";

export function MapeoFormModal({
  tipo,
  clave,
  claseId,
  activaInicial,
  clases,
  organismoId,
  catalogoError,
  onClose,
  onSaved,
}: {
  tipo: "runt" | "ot";
  clave?: string;
  claseId?: string;
  activaInicial?: boolean;
  clases: VehicleTariffClass[];
  organismoId?: string;
  catalogoError?: string | null;
  onClose: () => void;
  onSaved: () => void;
}) {
  const edicion = Boolean(clave);
  const etiquetaClave = tipo === "runt" ? "Clase RUNT" : "Etiqueta del organismo";
  const [valor, setValor] = useState(clave ?? "");
  const [canonica, setCanonica] = useState(claseId ?? "");
  const [activa, setActiva] = useState(activaInicial ?? true);
  const [errores, setErrores] = useState<{ clave?: string; canonica?: string }>({});
  const [general, setGeneral] = useState<string | null>(catalogoError ?? null);
  const [busy, setBusy] = useState(false);
  const claveRef = useRef<HTMLInputElement>(null);

  const opciones = useMemo(
    () =>
      clases
        .filter((c) => c.isActive)
        .map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` })),
    [clases],
  );

  const titulo = edicion
    ? tipo === "runt"
      ? "Editar mapeo RUNT"
      : "Editar mapeo"
    : tipo === "runt"
      ? "Nuevo mapeo RUNT"
      : "Nuevo mapeo";

  async function guardar(e: React.FormEvent) {
    e.preventDefault();
    const nuevos: { clave?: string; canonica?: string } = {};
    if (!edicion && !valor.trim()) nuevos.clave = `${etiquetaClave} es obligatorio.`;
    if (!canonica) nuevos.canonica = "La clase canónica es obligatoria.";
    setErrores(nuevos);
    if (nuevos.clave || nuevos.canonica) {
      if (nuevos.clave) claveRef.current?.focus();
      return;
    }
    if (catalogoError) {
      setGeneral(catalogoError);
      return;
    }
    setBusy(true);
    setGeneral(null);
    try {
      if (tipo === "runt") {
        await upsertRuntVehicleClassMaps([
          { runtClass: edicion ? clave! : valor.trim(), vehicleTariffClassId: canonica, isActive: activa },
        ]);
      } else if (organismoId) {
        await upsertTransitOfficeVehicleClassMaps(organismoId, [
          { otClass: edicion ? clave! : valor.trim(), vehicleTariffClassId: canonica, isActive: activa },
        ]);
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
      title={titulo}
      size="md"
      footer={
        <div className="flex justify-end gap-2">
          <Button variant="secondary" onClick={onClose} disabled={busy}>
            Cancelar
          </Button>
          <Button type="submit" form="mapeo-clase-form" variant="primary" cargando={busy}>
            Guardar
          </Button>
        </div>
      }
    >
      <form id="mapeo-clase-form" onSubmit={(e) => void guardar(e)} noValidate className="flex flex-col gap-4">
        {general && <InlineAlert tone="error">{general}</InlineAlert>}
        <div>
          <label htmlFor="mapeo-clave" className={LABEL_CLS}>
            {etiquetaClave}
          </label>
          <input
            id="mapeo-clave"
            ref={claveRef}
            value={valor}
            onChange={(e) => setValor(e.target.value)}
            maxLength={80}
            readOnly={edicion}
            aria-invalid={Boolean(errores.clave)}
            className={`${INPUT_CLS} ${errores.clave ? INPUT_ERROR_CLS : ""}`}
          />
          <p className={HINT_CLS}>{AYUDA_NORMALIZACION}</p>
          {errores.clave && (
            <p role="alert" className={FIELD_ERROR_CLS}>
              {errores.clave}
            </p>
          )}
        </div>
        <div>
          <SearchableSelect
            label="Clase canónica"
            options={opciones}
            value={canonica}
            onChange={setCanonica}
            placeholder="Elige una clase activa"
          />
          {errores.canonica && (
            <p role="alert" className={FIELD_ERROR_CLS}>
              {errores.canonica}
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
