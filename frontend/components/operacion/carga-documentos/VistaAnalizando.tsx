'use client';

import { Cargador } from '@flit/ui/Loader';
import { BarraProgreso } from '@flit/ui/BarraProgreso';
import { palabraDocumentos, textoAnalizandoDe, textoAvanceDe, type TipoLote } from '@/lib/tramites/carga-documentos/lote';

/**
 * Épica #14676 · HU 5.4 — lo que muestra la ventana mientras se sube el lote y se manda a analizar:
 * «Analizando documentos…» con el cargador del carrito grande, barra y «N de M documentos» (los ya enviados).
 * Al terminar el envío la ventana se cierra y sigue la tarjeta flotante. La región viva está montada desde el
 * primer render y solo dice el avance cada 10 %.
 */
export function VistaAnalizando({ hechos, total, tipo }: { hechos: number; total: number; tipo?: TipoLote }) {
  const tramo = total > 0 ? Math.floor(Math.min(100, (hechos / total) * 100) / 10) * 10 : 0;
  return (
    <div className="flex flex-col items-center gap-4 py-6 text-center" data-testid="vista-analizando">
      <div className="flit-cargador" aria-hidden="true">
        <Cargador />
      </div>
      <p className="text-lg font-semibold text-[color:var(--di-heading)]">{textoAnalizandoDe(tipo)}</p>
      {total > 0 ? (
        <div className="w-full max-w-sm">
          <BarraProgreso
            etiqueta={`Avance del envío de ${palabraDocumentos(tipo)}`}
            valor={hechos}
            maximo={total}
            textoValor={textoAvanceDe(hechos, total, tipo)}
          />
          <p className="mt-2 text-sm text-muted-foreground">{textoAvanceDe(hechos, total, tipo)}</p>
        </div>
      ) : null}
      <p className="max-w-sm text-sm text-muted-foreground">
        Estamos enviando tus {palabraDocumentos(tipo)}; no cierres esta ventana hasta que termine. Después puedes seguir trabajando: el
        avance queda en una tarjeta y te avisamos aquí cuando la revisión esté lista.
      </p>
      <p role="status" aria-live="polite" aria-atomic="true" className="sr-only">
        {tramo > 0 ? `Enviando ${palabraDocumentos(tipo)}: ${tramo} %.` : ''}
      </p>
    </div>
  );
}
