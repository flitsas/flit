'use client';

import { CotizacionTramite } from '@/components/cotizacion/CotizacionTramite';
import { TarjetaDetalle, type SeccionDetalleProps } from './primitivos';

/** Sección «Cotización» del detalle del trámite (HU #15308). */
export function TramiteDetalleCotizacion({
  instanceId,
  tenantId,
  item,
  estado,
  procedureTypeId,
  readOnly,
  recarga,
}: SeccionDetalleProps & {
  /** Estado del detalle, más reciente que el de la fila. */
  estado: string | null;
  procedureTypeId?: string;
  readOnly: boolean;
  /** Señal para volver a leer la cotización, sin desmontarla. */
  recarga?: number;
}) {
  return (
    // Comparte columna con la conciliación: cada tarjeta conserva su altura.
    <TarjetaDetalle titulo="Cotización" className="h-auto!">
      <CotizacionTramite
        instanceId={instanceId}
        tenantId={tenantId}
        estado={estado}
        familia={item.modalidad}
        readOnly={readOnly}
        procedureTypeId={procedureTypeId}
        nivelTitulo={5}
        recarga={recarga}
      />
    </TarjetaDetalle>
  );
}
