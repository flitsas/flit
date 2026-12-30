"use client";

import {
  useLayoutEffect,
  useRef,
  useState,
  type ClipboardEvent,
  type FocusEvent,
  type HTMLAttributes,
  type MouseEvent,
  type RefObject,
} from "react";
import {
  FIELD_ERROR_CLS,
  HINT_CLS,
  INPUT_CLS,
  INPUT_ERROR_CLS,
  LABEL_CLS,
} from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import { groupThousands } from "@/lib/format/currency";
import { ERROR_FORMATO, interpretarPesos } from "./interpretar-pesos";
import { ERROR_PORCENTAJE, interpretarPorcentaje, textoPorcentaje } from "./interpretar-porcentaje";

interface CampoNumeroProps {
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
}

/** Cómo se lee y se escribe un tipo de número. */
interface Formato {
  interpretar: (texto: string) => { tipo: "vacio" } | { tipo: "valido"; valor: number } | { tipo: "error"; mensaje: string };
  /** Texto que se conserva al salir del campo. */
  escribir: (valor: number) => string;
  /** Texto que se ve sin el foco. */
  mostrar: (valor: number) => string;
  errorFormato: string;
  teclado: HTMLAttributes<HTMLInputElement>["inputMode"];
}

const PESOS: Formato = {
  interpretar: interpretarPesos,
  escribir: String,
  mostrar: (valor) => groupThousands(String(valor)),
  errorFormato: ERROR_FORMATO,
  teclado: "numeric",
};
const PORCENTAJE: Formato = {
  interpretar: interpretarPorcentaje,
  escribir: textoPorcentaje,
  mostrar: textoPorcentaje,
  errorFormato: ERROR_PORCENTAJE,
  teclado: "decimal",
};

/** Campo de pesos enteros. Se lee con {@link interpretarPesos}. */
export const CampoPesos = (props: CampoNumeroProps) => <CampoNumero {...props} formato={PESOS} />;
/** Campo de porcentaje de 0 a 100. Se lee con {@link interpretarPorcentaje}, que entrega la fracción. */
export const CampoPorcentaje = (props: CampoNumeroProps) => <CampoNumero {...props} formato={PORCENTAJE} />;

/**
 * Al recibir el foco muestra lo escrito tal cual y lo selecciona, para que un valor nuevo reemplace al anterior; al salir le da formato si el valor es válido y, si no, conserva el texto y
 * avisa. Entrega texto: quien lo usa lo interpreta, también al enviar, porque Enter no saca el foco. Vacío no es un error
 * aquí.
 */
function CampoNumero({
  formato,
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
}: CampoNumeroProps & { formato: Formato }) {
  const [enfocado, setEnfocado] = useState(false);
  /** Campo recién enfocado, por seleccionar cuando ya muestre el texto sin formato. */
  const porSeleccionar = useRef<HTMLInputElement | null>(null);
  const leido = formato.interpretar(valor);
  const conFormato = leido.tipo === "valido" ? formato.mostrar(leido.valor) : valor;

  // Cambiar el texto quita la selección que hace el navegador: se repone después de pintarlo.
  useLayoutEffect(() => {
    if (enfocado) porSeleccionar.current?.select();
    porSeleccionar.current = null;
  }, [enfocado]);

  function alEntrar(e: FocusEvent<HTMLInputElement>) {
    if (!soloLectura) porSeleccionar.current = e.currentTarget;
    setEnfocado(true);
  }

  function alPulsar(e: MouseEvent<HTMLInputElement>) {
    const campo = e.currentTarget;
    if (soloLectura || e.button !== 0) return;
    if (document.activeElement !== campo) {
      // En un clic el navegador coloca el cursor después del foco y desharía la selección.
      e.preventDefault();
      campo.focus({ preventScroll: true });
    } else if (!e.shiftKey && campo.selectionStart === 0 && campo.selectionEnd === campo.value.length) {
      // Sobre un texto seleccionado, arrastrar lo movería. Sin selección, el navegador coloca el cursor y selecciona.
      campo.setSelectionRange(0, 0);
    }
  }

  function alSalir(e: FocusEvent<HTMLInputElement>) {
    // Al cambiar de ventana sigue siendo el elemento activo: conserva el texto y el cursor para cuando se vuelva.
    if (document.activeElement !== e.currentTarget) setEnfocado(false);
    if (leido.tipo === "error") return onError(leido.mensaje);
    if (leido.tipo === "vacio") return;
    const escrito = formato.escribir(leido.valor);
    if (escrito !== valor) onChange(escrito);
  }

  // El navegador quita los saltos al pegar en un campo de una línea: dos celdas de Excel quedarían como un solo número.
  function alPegar(e: ClipboardEvent) {
    if (!/[\n\r\t]/.test(e.clipboardData.getData("text").trim())) return;
    e.preventDefault();
    onError(formato.errorFormato);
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
        inputMode={formato.teclado}
        autoComplete="off"
        value={enfocado ? valor : conFormato}
        onChange={(e) => onChange(e.target.value)}
        onFocus={alEntrar}
        onMouseDown={alPulsar}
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
