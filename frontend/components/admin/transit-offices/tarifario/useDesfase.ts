import { useRef } from "react";
import { codigoError } from "@/lib/api/admin-ot-tarifario";

/** Errores que revelan un cambio ajeno. `true`: también cambió el registro que se usaba, no solo la lista. */
const CAMBIOS_AJENOS = new Map([
  ["conflicto_concurrencia", true],
  ["fila_no_encontrada", true],
  ["cobro_no_encontrado", true],
  ["grano_duplicado", false],
  ["tipo_flit_duplicado", false],
  ["cobro_duplicado", false],
]);

/**
 * Tras un error que revela que la lista en pantalla ya no es la del servidor, se vuelve a leer al cerrar el modal, por la
 * vía que sea. `onRecargar` recibe si además hay que dar por desactualizada la vista previa.
 */
export function useDesfase(onRecargar: (cambioElTarifario: boolean) => void) {
  /** `null`: la lista está al día. */
  const cambio = useRef<boolean | null>(null);
  return {
    anotar(err: unknown) {
      const nuevo = CAMBIOS_AJENOS.get(codigoError(err) ?? "");
      if (nuevo !== undefined) cambio.current = nuevo || cambio.current === true;
    },
    ponerAlDia() {
      if (cambio.current === null) return;
      onRecargar(cambio.current);
      cambio.current = null;
    },
  };
}
