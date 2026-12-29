"use client";

import { useId, useRef, useState, type FormEvent } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { Modal } from "@/components/atom/Modal";
import {
  FIELD_ERROR_CLS,
  HINT_CLS,
  INPUT_CLS,
  INPUT_ERROR_CLS,
  LABEL_CLS,
} from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import {
  codigoError,
  crearAnioTarifario,
  mensajeErrorTarifario,
  type AnioTarifario,
} from "@/lib/api/admin-ot-tarifario";
import { digitsOnly } from "@/lib/format/currency";

const FUERA_DE_RANGO = "El año debe estar entre 2020 y 2100.";
const ERRORES_CAMPO = new Map([
  ["anio_obligatorio", "Escribe el año."],
  ["anio_invalido", FUERA_DE_RANGO],
  ["anio_duplicado", "Ese año ya existe. Elígelo en la lista."],
]);

export function NuevoAnioModal({
  propuesto,
  onClose,
  onCreado,
  onDuplicado,
}: {
  propuesto: number;
  onClose: () => void;
  onCreado: (anio: AnioTarifario) => void;
  /** Otra persona pudo crearlo: la lista de la pantalla debe actualizarse. */
  onDuplicado: () => void;
}) {
  const id = useId();
  const [valor, setValor] = useState(String(propuesto));
  const [errorCampo, setErrorCampo] = useState<string | null>(null);
  const [errorGeneral, setErrorGeneral] = useState<string | null>(null);
  const [enviando, setEnviando] = useState(false);
  const campoRef = useRef<HTMLInputElement>(null);

  function rechazar(mensaje: string) {
    setErrorCampo(mensaje);
    campoRef.current?.focus();
  }

  async function crear(e: FormEvent) {
    e.preventDefault();
    if (enviando) return;
    setErrorCampo(null);
    setErrorGeneral(null);
    if (!valor) return rechazar("Escribe el año.");
    const year = Number(valor);
    if (year < 2020 || year > 2100) return rechazar(FUERA_DE_RANGO);
    setEnviando(true);
    try {
      onCreado(await crearAnioTarifario(year));
    } catch (err) {
      setEnviando(false);
      const codigo = codigoError(err) ?? "";
      const deCampo = ERRORES_CAMPO.get(codigo);
      if (deCampo) rechazar(deCampo);
      else setErrorGeneral(mensajeErrorTarifario(err, "No se pudo crear el año. Inténtalo de nuevo."));
      if (codigo === "anio_duplicado") onDuplicado();
    }
  }

  return (
    <Modal
      open
      onClose={onClose}
      busy={enviando}
      size="sm"
      title="Nuevo año tarifario"
      footer={
        <div className="flex flex-wrap justify-end gap-2">
          <Button variant="secondary" onClick={onClose} disabled={enviando}>
            Cancelar
          </Button>
          <Button type="submit" form={`${id}-form`} cargando={enviando}>
            Crear año
          </Button>
        </div>
      }
    >
      <form id={`${id}-form`} onSubmit={(e) => void crear(e)} noValidate className="flex flex-col gap-4">
        {errorGeneral && <InlineAlert tone="error">{errorGeneral}</InlineAlert>}
        <div>
          <label htmlFor={`${id}-anio`} className={LABEL_CLS}>
            Año
          </label>
          <input
            id={`${id}-anio`}
            ref={campoRef}
            type="text"
            inputMode="numeric"
            autoComplete="off"
            maxLength={4}
            value={valor}
            onChange={(e) => setValor(digitsOnly(e.target.value).slice(0, 4))}
            aria-invalid={Boolean(errorCampo)}
            aria-describedby={errorCampo ? `${id}-error ${id}-ayuda` : `${id}-ayuda`}
            className={`${INPUT_CLS} ${errorCampo ? INPUT_ERROR_CLS : ""}`}
          />
          {errorCampo && (
            <p id={`${id}-error`} role="alert" className={FIELD_ERROR_CLS}>
              {errorCampo}
            </p>
          )}
          <p id={`${id}-ayuda`} className={HINT_CLS}>
            El año se crea vacío y queda disponible para todos los organismos. No copia tarifas de otro año.
          </p>
        </div>
      </form>
    </Modal>
  );
}
