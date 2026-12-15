import { EtiquetaEstado } from '@/components/operacion/EtiquetaEstado';
import { estadoLabel } from '@/lib/tramites/estados';

/**
 * Épica #14676 — chip de estado del trámite, el mismo del listado (`estadoChipClass` / `estadoChipStyle` /
 * `estadoLabel` vía `EtiquetaEstado`). Pieza pequeña propia de la carga de documentos para no tocar `TramitesTable`.
 */
export function ChipEstadoTramite({ estado, className = '' }: { estado: string; className?: string }) {
  return (
    <EtiquetaEstado estado={estado} className={className}>
      {estadoLabel(estado)}
    </EtiquetaEstado>
  );
}
