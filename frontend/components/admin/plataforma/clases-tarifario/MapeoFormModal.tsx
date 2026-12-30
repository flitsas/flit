"use client";

import { useMemo, useRef, useState } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { Modal } from "@/components/atom/Modal";
import { SearchableSelect } from "@/components/atom/SearchableSelect";
import {
  esClaseInactiva,
  mensajeErrorClasesTarifario,
  upsertRuntVehicleClassMaps,
  upsertTransitOfficeVehicleClassMaps,
} from "@/lib/api/admin-plataforma-clases-tarifario";
import { CatalogoErrorAlert } from "./CatalogoErrorAlert";
import {
  AYUDA_NORMALIZACION,
  FIELD_ERROR_CLS,
  HINT_CLS,
  INPUT_CLS,
  INPUT_ERROR_CLS,
  LABEL_CLS,
  etiquetaCanonico,
} from "./clases-tarifario-ui";
import type { CatalogoClases } from "./useClasesCanonicas";

const CANONICA_ID = "mapeo-canonica";

export function MapeoFormModal({
  tipo,
  clave,
  claseId,
  claseCodigo,
  activaInicial,
  catalogo,
  organismoId,
  onClose,
  onSaved,
}: {
  tipo: "runt" | "ot";
  clave?: string;
  claseId?: string;
  /** Código de la clase guardada: la nombra cuando el catálogo no cargó. */
  claseCodigo?: string;
  activaInicial?: boolean;
  catalogo: CatalogoClases;
  organismoId?: string;
  onClose: () => void;
  onSaved: () => void;
}) {
  const edicion = Boolean(clave);
  const etiquetaClave = tipo === "runt" ? "Clase RUNT" : "Etiqueta del organismo";
  const [valor, setValor] = useState(clave ?? "");
  /** Lo que eligió el usuario; null mientras no toca el selector. */
  const [elegida, setElegida] = useState<string | null>(null);
  const [activa, setActiva] = useState(activaInicial ?? true);
  const [errores, setErrores] = useState<{ clave?: string; canonica?: string }>({});
  const [general, setGeneral] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const claveRef = useRef<HTMLInputElement>(null);

  const { clases } = catalogo;
  const actual = clases.find((c) => c.id === claseId);
  const actualInactiva = actual !== undefined && !actual.isActive;

  const opciones = useMemo(() => {
    const activas = clases
      .filter((c) => c.isActive)
      .map((c) => ({ value: c.id, label: etiquetaCanonico(c.code, c.name) }));
    // Sin catálogo no se sabe el nombre ni el estado de la clase guardada, pero sí cuál es.
    if (claseId && claseCodigo && !actual) activas.unshift({ value: claseId, label: claseCodigo });
    return activas;
  }, [clases, claseId, claseCodigo, actual]);

  // Solo vale una clase que se ofrece hoy: si dejó de estar activa, el selector queda vacío y hay que elegir otra.
  const candidata = elegida ?? claseId ?? "";
  const canonica = opciones.some((o) => o.value === candidata) ? candidata : "";
  // Sin cambio de clase se envía solo el estado, para no pisar la que otra persona haya puesto (CR-6).
  const soloEstado = edicion && (elegida ?? claseId) === claseId;

  const avisoInactiva = actualInactiva && !canonica;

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
    if (!edicion && !valor.trim()) {
      nuevos.clave = tipo === "runt" ? "La clase RUNT es obligatoria." : "La etiqueta del organismo es obligatoria.";
    }
    if (!canonica && !(soloEstado && !activa)) {
      nuevos.canonica =
        soloEstado && actualInactiva
          ? "Elige una clase activa, o desmarca «Activa» para dejar el mapeo inactivo."
          : "La clase canónica es obligatoria.";
    }
    setErrores(nuevos);
    if (nuevos.clave || nuevos.canonica) {
      if (nuevos.clave) claveRef.current?.focus();
      else document.getElementById(CANONICA_ID)?.focus();
      return;
    }
    // Con el catálogo caído no se cambia de clase, pero sí de estado. El aviso con Reintentar ya está a la vista.
    if (catalogo.fallo && !soloEstado) return;
    const cambio = { ...(soloEstado ? {} : { vehicleTariffClassId: canonica }), isActive: activa };
    setBusy(true);
    setGeneral(null);
    try {
      if (tipo === "runt") {
        await upsertRuntVehicleClassMaps([{ runtClass: edicion ? clave! : valor.trim(), ...cambio }]);
      } else if (organismoId) {
        await upsertTransitOfficeVehicleClassMaps(organismoId, [
          { otClass: edicion ? clave! : valor.trim(), ...cambio },
        ]);
      }
      onSaved();
    } catch (err) {
      setGeneral(mensajeErrorClasesTarifario(err));
      if (esClaseInactiva(err)) catalogo.recargar();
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
        <CatalogoErrorAlert catalogo={catalogo} />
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
            aria-describedby={errores.clave ? "mapeo-clave-ayuda mapeo-clave-error" : "mapeo-clave-ayuda"}
            className={`${INPUT_CLS} ${errores.clave ? INPUT_ERROR_CLS : ""}`}
          />
          <p id="mapeo-clave-ayuda" className={HINT_CLS}>{AYUDA_NORMALIZACION}</p>
          {errores.clave && (
            <p id="mapeo-clave-error" role="alert" className={FIELD_ERROR_CLS}>
              {errores.clave}
            </p>
          )}
        </div>
        <div>
          {/* Encima del selector: su lista se abre hacia abajo al recibir el foco y taparía estos textos. */}
          {avisoInactiva && (
            <p id="mapeo-canonica-aviso" className={`${HINT_CLS} mb-2`}>
              La clase actual, {etiquetaCanonico(actual.code, actual.name)}, está inactiva. Elige una clase activa para
              usar este mapeo.
            </p>
          )}
          {errores.canonica && (
            <p id="mapeo-canonica-error" role="alert" className={`${FIELD_ERROR_CLS} mb-2`}>
              {errores.canonica}
            </p>
          )}
          <SearchableSelect
            id={CANONICA_ID}
            label="Clase canónica"
            options={opciones}
            value={canonica}
            onChange={setElegida}
            placeholder="Elige una clase activa"
            invalid={Boolean(errores.canonica)}
            describedBy={
              [avisoInactiva && "mapeo-canonica-aviso", errores.canonica && "mapeo-canonica-error"]
                .filter(Boolean)
                .join(" ") || undefined
            }
          />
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
