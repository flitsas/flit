"use client";

import { useState } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { Modal } from "@flit/ui/Modal";
import type { CatalogoRepositorio } from "@/lib/catalogo/repositorio";
import type { ServicioCatalogo } from "@/lib/catalogo/tipos";

/** Mensaje claro para cualquier fallo de la API, sin exponer detalles técnicos. */
function mensajeDe(error: unknown, accion: string): string {
  return error instanceof Error && error.message ? error.message : `No se pudo ${accion}. Intenta de nuevo.`;
}

interface AccionProps {
  repo: CatalogoRepositorio;
  servicio: ServicioCatalogo;
  onCerrar: () => void;
  onHecho: (mensaje: string) => void;
}

/** Confirma la eliminación. Si el servicio tiene clientes habilitados, la API lo rechaza y el motivo se muestra aquí. La edición tiene su propia pantalla. */
export function EliminarServicioModal({ repo, servicio, onCerrar, onHecho }: AccionProps) {
  const [eliminando, setEliminando] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const eliminar = async () => {
    setEliminando(true);
    setError(null);
    try {
      await repo.eliminar(servicio.codigo);
      onHecho(`«${servicio.nombre}» se eliminó del catálogo.`);
    } catch (e) {
      setError(mensajeDe(e, "eliminar el servicio"));
    } finally {
      setEliminando(false);
    }
  };

  return (
    <Modal
      open
      onClose={onCerrar}
      busy={eliminando}
      title="Eliminar servicio"
      description={`«${servicio.nombre}» dejará de estar en el catálogo. Esta acción no se puede deshacer.`}
      footer={
        <div className="flex justify-end gap-2">
          <Button variant="secondary" onClick={onCerrar} disabled={eliminando}>
            Cancelar
          </Button>
          <Button variant="alerta" onClick={eliminar} disabled={eliminando}>
            {eliminando ? "Eliminando…" : "Eliminar servicio"}
          </Button>
        </div>
      }
    >
      {error ? (
        <InlineAlert tone="error" title="No se pudo eliminar">
          {error}
        </InlineAlert>
      ) : null}
    </Modal>
  );
}
