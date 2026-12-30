"use client";

import { useState, type ClipboardEvent, type RefObject } from "react";
import {
  FIELD_ERROR_CLS,
  HINT_CLS,
  INPUT_CLS,
  INPUT_ERROR_CLS,
  LABEL_CLS,
} from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import { groupThousands } from "@/lib/format/currency";
import { ERROR_FORMATO, interpretarPesos } from "./interpretar-pesos";

/**
 * Campo de pesos enteros. Con el foco muestra lo escrito tal cual; al salir agrupa miles si el valor es válido y, si no,
 * conserva el texto y avisa. Entrega texto: quien lo usa lo lee con {@link interpretarPesos}, también al enviar, porque
 * Enter no saca el foco. Vacío no es un error aquí.
 */
export function CampoPesos({
  id,
  etiqueta,
  etiquetaOculta = false,
  valor,
  onChange,
  onError,
  ayuda,
  error,
  obligatorio = false,
  soloLectura = false,
  anunciarError = true,
  campoRef,
}: {
  id: string;
  etiqueta: string;
  /** La etiqueta queda solo para lectores de pantalla: en una tabla ya la da el encabezado. */
  etiquetaOculta?: boolean;
  valor: string;
  /** Texto escrito, sin interpretar. */
  onChange: (texto: string) => void;
  /** Error de lo escrito al salir del campo o al pegar varias celdas; se muestra con `error`. */
  onError: (mensaje: string) => void;
  ayuda?: string;
  error?: string;
  obligatorio?: boolean;
  soloLectura?: boolean;
  /** `false`: el error se ve y describe el campo, pero no se anuncia al aparecer. */
  anunciarError?: boolean;
  campoRef?: RefObject<HTMLInputElement | null>;
}) {
  const [enfocado, setEnfocado] = useState(false);
  const pesos = interpretarPesos(valor);
  const agrupado = pesos.tipo === "valido" ? groupThousands(String(pesos.valor)) : valor;

  function alSalir() {
    setEnfocado(false);
    if (pesos.tipo === "error") onError(pesos.mensaje);
    else if (pesos.tipo === "valido" && String(pesos.valor) !== valor) onChange(String(pesos.valor));
  }

  // El navegador quita los saltos al pegar en un campo de una línea: dos celdas de Excel quedarían como un solo número.
  function alPegar(e: ClipboardEvent) {
    if (!/[\n\r\t]/.test(e.clipboardData.getData("text").trim())) return;
    e.preventDefault();
    onError(ERROR_FORMATO);
  }

  const descripcion = [error && `${id}-error`, ayuda && `${id}-ayuda`].filter(Boolean).join(" ");
  return (
    <div>
      <label htmlFor={id} className={etiquetaOculta ? "sr-only" : LABEL_CLS}>
        {etiqueta}
      </label>
      <input
        id={id}
        ref={campoRef}
        type="text"
        inputMode="numeric"
        autoComplete="off"
        value={enfocado ? valor : agrupado}
        onChange={(e) => onChange(e.target.value)}
        onFocus={() => setEnfocado(true)}
        onBlur={alSalir}
        onPaste={alPegar}
        required={obligatorio}
        readOnly={soloLectura}
        aria-invalid={Boolean(error)}
        aria-describedby={descripcion || undefined}
        className={`${INPUT_CLS} ${error ? INPUT_ERROR_CLS : ""}`}
      />
      {error && (
        <p id={`${id}-error`} role={anunciarError ? "alert" : undefined} className={FIELD_ERROR_CLS}>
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
