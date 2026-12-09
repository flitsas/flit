'use client';

import { Suspense } from 'react';
import Link from 'next/link';
import { CabeceraModulo } from '@flit/ui/CabeceraModulo';
import { EnvioOtMasivoFlow } from '@/components/operacion/envio-ot-masivo/EnvioOtMasivoFlow';

/**
 * HU #14910 — /tramites/cambio-masivo-entregado: pasa en bloque trámites de «asignado» a «entregado» con la
 * lógica de «Enviar al OT». El permiso `tramites.enviar-al-ot.masivo` se comprueba dentro del flujo.
 */
export default function CambioMasivoEntregadoPage() {
  return (
    <div className="flex flex-col gap-4">
      <CabeceraModulo
        icono="tramites"
        titulo="Cambio masivo a entregado"
        descripcion="Pasa un lote de trámites de asignado a entregado, con la misma lógica de «Enviar al OT»."
        acciones={
          <Link href="/tramites" className="text-sm font-semibold text-[color:var(--di-action)] underline underline-offset-[3px]">
            Volver a trámites
          </Link>
        }
      />
      <Suspense fallback={null}>
        <EnvioOtMasivoFlow />
      </Suspense>
    </div>
  );
}
