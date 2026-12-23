"use client";

import { InlineAlert } from "@flit/ui";
import { controlCls } from "@/components/ui/estilos";

/** Falló el refresco automático: se conserva lo que había y se dice que puede haber cambiado. */
export function AvisoDesactualizado({ texto, onActualizar }: { texto: string; onActualizar: () => void }) {
  return (
    <InlineAlert
      tone="warning"
      compact
      action={
        <button type="button" className={controlCls(false)} onClick={onActualizar}>
          Actualizar
        </button>
      }
    >
      {texto}
    </InlineAlert>
  );
}
