import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@/components/atom/InlineAlert";
import type { CatalogoClases } from "./useClasesCanonicas";

export const CATALOGO_ERROR = "No se pudieron cargar las clases canónicas para el formulario.";

/** Aviso de catálogo caído con Reintentar: en las pestañas de mapeo y dentro de su modal. */
export function CatalogoErrorAlert({ catalogo }: { catalogo: CatalogoClases }) {
  if (!catalogo.fallo) return null;
  return (
    <InlineAlert
      tone="error"
      action={
        <Button variant="ghost" size="sm" onClick={catalogo.recargar} cargando={catalogo.status === "loading"}>
          Reintentar
        </Button>
      }
    >
      {CATALOGO_ERROR}
    </InlineAlert>
  );
}
