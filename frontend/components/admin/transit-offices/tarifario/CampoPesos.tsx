"use client";

import type { RefObject } from "react";
import {
  FIELD_ERROR_CLS,
  HINT_CLS,
  INPUT_CLS,
  INPUT_ERROR_CLS,
  LABEL_CLS,
} from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import { digitsOnly, groupThousands } from "@/lib/format/currency";

const MAX_DIGITOS = 12;

/** Campo de pesos enteros: agrupa miles al escribir y entrega solo dígitos (`""` si está vacío). */
export function CampoPesos({
  id,
  etiqueta,
  valor,
  onChange,
  ayuda,
  error,
  obligatorio = false,
  soloLectura = false,
  campoRef,
}: {
  id: string;
  etiqueta: string;
  valor: string;
  onChange: (digitos: string) => void;
  ayuda?: string;
  error?: string;
  obligatorio?: boolean;
  soloLectura?: boolean;
  campoRef?: RefObject<HTMLInputElement | null>;
}) {
  const descripcion = [error && `${id}-error`, ayuda && `${id}-ayuda`].filter(Boolean).join(" ");
  return (
    <div>
      <label htmlFor={id} className={LABEL_CLS}>
        {etiqueta}
      </label>
      <input
        id={id}
        ref={campoRef}
        type="text"
        inputMode="numeric"
        autoComplete="off"
        value={groupThousands(valor)}
        onChange={(e) => onChange(digitsOnly(e.target.value).slice(0, MAX_DIGITOS))}
        required={obligatorio}
        readOnly={soloLectura}
        aria-invalid={Boolean(error)}
        aria-describedby={descripcion || undefined}
        className={`${INPUT_CLS} ${error ? INPUT_ERROR_CLS : ""}`}
      />
      {error && (
        <p id={`${id}-error`} role="alert" className={FIELD_ERROR_CLS}>
          {error}
        </p>
      )}
      {ayuda && (
        <p id={`${id}-ayuda`} className={HINT_CLS}>
          {ayuda}
        </p>
      )}
    </div>
  );
}
