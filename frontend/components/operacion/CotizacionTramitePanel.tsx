'use client';

import { CotizacionTramite } from '@/components/cotizacion/CotizacionTramite';
import type { ProcedureFamily } from '@/lib/api/types/procedure-parametrization';
import { WizardAccordion } from './WizardAccordion';
import { useWizardReadOnly } from './WizardReadOnlyContext';

/**
 * HU #15307 — cotización en el Resumen del asistente. Va fuera de `MatriculaResumen`: sus celdas se confundirían con
 * datos del FUR. No condiciona radicar.
 */
export function CotizacionTramitePanel({
  instanceId,
  estado,
  familia,
  procedureTypeId,
}: {
  instanceId: string;
  /** `null` mientras no se conoce. */
  estado: string | null;
  familia: ProcedureFamily | null;
  procedureTypeId?: string;
}) {
  const readOnly = useWizardReadOnly();
  return (
    <WizardAccordion title="Cotización" level="h3" defaultOpen keepMounted testId="cotizacion-tramite-panel">
      <CotizacionTramite
        instanceId={instanceId}
        estado={estado}
        familia={familia}
        readOnly={readOnly}
        procedureTypeId={procedureTypeId}
        nivelTitulo={4}
      />
    </WizardAccordion>
  );
}
