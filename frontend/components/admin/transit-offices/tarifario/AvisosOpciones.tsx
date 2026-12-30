import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@/components/atom/InlineAlert";

/** Estado de los catálogos del formulario de filas: cargando, con error o sin nada que elegir. */
export function AvisosOpciones({
  status,
  sinCatalogo,
  onReintentar,
}: {
  status: "loading" | "error" | "ready";
  sinCatalogo: boolean;
  onReintentar: () => void;
}) {
  return (
    <>
      {status === "loading" && (
        <p role="status" className="text-sm">
          Cargando opciones…
        </p>
      )}
      {status === "error" && (
        <InlineAlert
          tone="error"
          action={
            <Button size="sm" variant="secondary" onClick={onReintentar}>
              Reintentar
            </Button>
          }
        >
          No se pudieron cargar las opciones del formulario.
        </InlineAlert>
      )}
      {sinCatalogo && (
        <InlineAlert tone="warning">
          No hay clases o trámites activos en el catálogo. Revisa Plataforma, Clases de tarifario.
        </InlineAlert>
      )}
    </>
  );
}
