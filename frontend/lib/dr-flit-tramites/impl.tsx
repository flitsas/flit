"use client";

/**
 * Parte pesada de la Gestión de Trámites en DR. FLIT (búsquedas, mappers y tarjetas): chunk diferido que se
 * descarga la primera vez que el usuario ejecuta una búsqueda o al restaurar un resultado guardado.
 */
import { DrFlitHistorialPlacaLink } from "./DrFlitHistorialPlacaLink";
import { DrFlitTramiteResults } from "./DrFlitTramiteResults";
import { DrFlitValidacionResults } from "./DrFlitValidacionResults";
import { DrFlitValidacionesLink } from "./DrFlitValidacionesLink";
import type { DrFlitTramiteResult, DrFlitValidacionResult } from "./types";

export { searchTramites, searchValidaciones } from "./search";

/** Resultado de las búsquedas de trámites tal como se guarda en la conversación. */
export interface TramitesCapabilityResult {
  items: DrFlitTramiteResult[];
  total: number;
  /** HU-C — atajo a «Historial por placa»; solo se muestra con resultados. */
  historialHref: string | null;
}

export interface ValidacionesCapabilityResult {
  items: DrFlitValidacionResult[];
  href: string;
}

export function TramitesResultView({
  result,
  navigate,
}: {
  result: TramitesCapabilityResult;
  navigate: (href: string) => void;
}) {
  return (
    <>
      <DrFlitTramiteResults results={result.items} onOpen={navigate} />
      {result.historialHref && result.items.length > 0 && (
        <DrFlitHistorialPlacaLink href={result.historialHref} onOpen={navigate} />
      )}
    </>
  );
}

export function ValidacionesResultView({
  result,
  navigate,
}: {
  result: ValidacionesCapabilityResult;
  navigate: (href: string) => void;
}) {
  return (
    <>
      {result.items.length > 0 && <DrFlitValidacionResults results={result.items} onOpen={navigate} />}
      <DrFlitValidacionesLink href={result.href} onOpen={navigate} />
    </>
  );
}
