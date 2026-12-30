import { useEffect, useRef, useState, type ReactNode, type RefObject } from "react";
import { Button, buttonClass } from "@flit/ui/Button";

/**
 * Cerrar un formulario con cambios pide confirmarlo en el pie, sin abrir otro modal. `pie` son los botones que sustituyen a
 * los del formulario mientras se decide; `null` si no hay nada que decidir.
 */
export function useSalidaConCambios({
  conCambios,
  onCerrar,
  formRef,
  idAlSeguir,
}: {
  conCambios: boolean;
  onCerrar: () => void;
  formRef: RefObject<HTMLFormElement | null>;
  /** Elemento que toma el foco al seguir editando si antes no estaba en el formulario. */
  idAlSeguir: string;
}): { salir: () => void; pie: ReactNode } {
  const [saliendo, setSaliendo] = useState(false);
  const seguirRef = useRef<HTMLButtonElement>(null);
  /** Control que tenía el foco al pedir la salida. */
  const previoRef = useRef<Element | null>(null);

  useEffect(() => {
    if (saliendo) seguirRef.current?.focus();
  }, [saliendo]);

  function salir() {
    if (!conCambios) return onCerrar();
    if (saliendo) return;
    previoRef.current = document.activeElement;
    setSaliendo(true);
  }

  function seguir() {
    setSaliendo(false);
    const previo = previoRef.current;
    const dentro = previo && formRef.current?.contains(previo);
    const destino = dentro ? previo : document.getElementById(idAlSeguir);
    // Si el foco no estaba en un campo, el formulario se queda donde se estaba leyendo.
    (destino as HTMLElement | null)?.focus({ preventScroll: !dentro });
  }

  const pie = saliendo ? (
    <>
      <p role="status" className="mr-auto self-center text-sm font-medium">
        Tienes cambios sin guardar.
      </p>
      <button ref={seguirRef} type="button" onClick={seguir} className={buttonClass({ variant: "secondary" })}>
        Seguir editando
      </button>
      <Button variant="alerta" onClick={onCerrar}>
        Descartar cambios
      </Button>
    </>
  ) : null;
  return { salir, pie };
}
