"use client";

import { useId } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import type { FalloPrueba } from "./usePruebaContrato";

interface Props {
  /** Por qué no se puede probar. Con motivo no se pinta el botón. */
  motivoSinPrueba?: string;
  probando: boolean;
  probado: boolean;
  /** Cuántos datos trajo la prueba; sin valor cuando el servidor no los detalla. */
  cantidadDatos?: number;
  fallo: FalloPrueba | null;
  /** El botón de probar es el principal solo mientras sea el siguiente paso natural. */
  principal: boolean;
  onProbar: () => void;
}

/** Sección «1. Prueba el servicio» del paso Mapeo. */
export function PruebaServicio({ motivoSinPrueba, probando, probado, cantidadDatos, fallo, principal, onProbar }: Props) {
  const id = useId();
  return (
    <section aria-labelledby={id} className="flex flex-col gap-3">
      <div>
        <h3 id={id} className="text-base font-semibold text-[color:var(--di-text-primary)]">
          1. Prueba el servicio
        </h3>
        <p className="text-sm text-[color:var(--di-text-secondary)]">
          Hace una consulta real al proveedor con un dato de prueba de FLIT. No guarda ni cobra nada.
        </p>
      </div>

      {motivoSinPrueba ? (
        <InlineAlert tone="info" title="No se puede probar" vivo={false}>
          {motivoSinPrueba}
        </InlineAlert>
      ) : (
        <div>
          <Button
            variant={principal ? "primary" : "secondary"}
            onClick={probando ? undefined : onProbar}
            aria-disabled={probando || undefined}
            aria-busy={probando || undefined}
            className="aria-disabled:cursor-progress aria-disabled:opacity-60"
          >
            {probado ? "Volver a probar" : "Probar con el proveedor"}
          </Button>
        </div>
      )}

      {probando ? <VehicleLoader label="Consultando al proveedor…" /> : null}

      {probado && !probando && !fallo ? (
        <InlineAlert
          tone="success"
          title={
            cantidadDatos === undefined
              ? "Respuesta recibida"
              : `Respuesta recibida: ${cantidadDatos} ${cantidadDatos === 1 ? "dato" : "datos"}`
          }
        >
          Abajo ves la respuesta tal cual la devolvió el proveedor.
        </InlineAlert>
      ) : null}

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
    </section>
  );
}
