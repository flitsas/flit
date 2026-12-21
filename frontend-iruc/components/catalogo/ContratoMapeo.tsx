"use client";

import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import type { ContratoServicio as Contrato } from "@/lib/catalogo/contrato";
import { ContratoServicio } from "./ContratoServicio";
import type { FalloPrueba } from "./usePruebaContrato";

interface Props {
  contrato: Contrato;
  /** Por qué no se puede probar todavía. Con motivo no se pinta el botón. */
  motivoSinPrueba?: string;
  probando: boolean;
  probado: boolean;
  fallo: FalloPrueba | null;
  onProbar: () => void;
}

/** Panel «Contrato del servicio» del paso Mapeo: la prueba con el proveedor y el contrato que resulta. */
export function ContratoMapeo({ contrato, motivoSinPrueba, probando, probado, fallo, onProbar }: Props) {
  return (
    <div className="flex flex-col gap-3 border-t border-[color:var(--di-border)] pt-4">
      {motivoSinPrueba ? (
        <InlineAlert tone="info" title="Todavía no se puede probar con el proveedor" vivo={false}>
          {motivoSinPrueba}
        </InlineAlert>
      ) : (
        <div className="flex flex-wrap items-center gap-3">
          <Button
            variant="secondary"
            onClick={probando ? undefined : onProbar}
            aria-disabled={probando || undefined}
            aria-busy={probando || undefined}
            className="aria-disabled:cursor-progress aria-disabled:opacity-60"
          >
            Probar con un dato de ejemplo
          </Button>
          <p className="text-xs text-[color:var(--di-text-secondary)]">
            Usa la empresa de pruebas de FLIT y su dato de ejemplo. La respuesta se muestra enmascarada, sin datos personales.
          </p>
        </div>
      )}

      {probando ? <VehicleLoader label="Consultando al proveedor…" /> : null}
      <p role="status" className="sr-only">
        {probado && !probando ? "Prueba lista. El contrato muestra la respuesta del proveedor." : ""}
      </p>
      {fallo && !probando && !motivoSinPrueba ? (
        <InlineAlert
          tone="error"
          title="No se pudo probar"
          action={
            fallo.reintentable ? (
              <Button variant="secondary" size="sm" onClick={onProbar}>
                Reintentar
              </Button>
            ) : undefined
          }
        >
          {fallo.mensaje}
        </InlineAlert>
      ) : null}

      <ContratoServicio contrato={contrato} />
    </div>
  );
}
