'use client';

import { useId } from 'react';
import { InlineAlert } from '@flit/ui/InlineAlert';
import { Icono } from '@flit/ui/Icono';
import {
  TABLA_HEADER_BG,
  TABLA_HEADER_CELL_CLS,
  TABLA_HEADER_FG,
  TABLA_MOVIL_CELL_CLS,
  TABLA_MOVIL_CELL_TITULO_CLS,
  TABLA_MOVIL_ROW_CLS,
  TABLA_MOVIL_TABLE_CLS,
  TABLA_MOVIL_TBODY_CLS,
  TABLA_MOVIL_THEAD_CLS,
  TABLA_ROW_HOVER_CLS,
  TABLA_TARJETA_CLS,
} from '@flit/ui/table-styles';
import {
  TEXTO_NINGUNA_ADJUNTADA,
  TEXTO_RESULTADO_ADJUNTADA,
  TEXTO_RESULTADO_REEMPLAZADA,
  TEXTO_TRAMITES_DE_LA_CARGA,
  textoDeEllasReemplazaron,
  textoLicenciasAdjuntadas,
  motivoResultadoLicencia,
  textoNoSeCargo,
} from '@/lib/tramites/carga-documentos/licencias';
import type { ResultadoLote, TramiteResultado } from '@/lib/tramites/carga-documentos/resultado';

/**
 * Épica #14676 · HU #15067 — el resultado del lote de LICENCIAS del OT: una línea que dice cuántas se adjuntaron y que
 * los trámites siguen en su estado (el OT solo adjunta: no aprueba ni cambia el estado), y la lista por trámite
 * (ID · placa · resultado) con el modelo de Trámites. El resultado nunca depende solo del color: lleva texto e icono.
 */

const TD = `px-3.5 py-2.5 align-middle text-sm ${TABLA_MOVIL_CELL_CLS}`;
const TD_TITULO = `${TD} ${TABLA_MOVIL_CELL_TITULO_CLS}`;

const etiquetaTramite = (t: Pick<TramiteResultado, 'tramiteId' | 'placa'>) =>
  t.placa ? `${t.tramiteId} · ${t.placa}` : t.tramiteId;

/** Motivo breve del primer archivo que no entró del trámite. */
function motivoNoCargo(t: TramiteResultado): string {
  const a = t.archivosNoCargados[0];
  return textoNoSeCargo((a && motivoResultadoLicencia(a)) || 'inténtalo de nuevo.');
}

export function ResultadoLicencias({ datos }: { datos: ResultadoLote }) {
  const id = useId();
  const { cargados, reemplazados } = datos.resumen;
  return (
    <div className="flex flex-col gap-3" data-testid="resultado-licencias">
      {cargados > 0 ? (
        <InlineAlert tone="success" vivo={false}>
          <span data-testid="resultado-licencias-adjuntadas" className="font-semibold">
            {textoLicenciasAdjuntadas(cargados)}
          </span>
          {reemplazados > 0 ? <span className="block text-xs">{textoDeEllasReemplazaron(reemplazados)}</span> : null}
        </InlineAlert>
      ) : (
        <InlineAlert tone="warning" vivo={false}>
          {TEXTO_NINGUNA_ADJUNTADA}
        </InlineAlert>
      )}

      {datos.porTramite.length > 0 ? (
        <section aria-labelledby={id} className="flex flex-col gap-2">
          <h3 id={id} className="m-0 text-base font-bold text-[color:var(--di-heading)]">
            {TEXTO_TRAMITES_DE_LA_CARGA}
          </h3>
          <div className={TABLA_TARJETA_CLS}>
            <table className={`w-full border-collapse text-left ${TABLA_MOVIL_TABLE_CLS}`} aria-labelledby={id}>
              <thead className={TABLA_MOVIL_THEAD_CLS}>
                <tr>
                  {['Trámite', 'Resultado'].map((c) => (
                    <th key={c} scope="col" className={TABLA_HEADER_CELL_CLS} style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}>
                      {c}
                    </th>
                  ))}
                </tr>
              </thead>
              <tbody className={TABLA_MOVIL_TBODY_CLS}>
                {datos.porTramite.map((t) => {
                  const ok = t.resultadoLicencia === 'adjuntada' || t.resultadoLicencia === 'reemplazada';
                  return (
                    <tr key={t.instanceId || t.tramiteId} className={`${TABLA_ROW_HOVER_CLS} ${TABLA_MOVIL_ROW_CLS}`} data-testid="fila-licencia-resultado">
                      <td className={TD_TITULO} data-label="Trámite">
                        <span className="font-semibold">{etiquetaTramite(t)}</span>
                      </td>
                      <td className={TD} data-label="Resultado">
                        <span
                          className="inline-flex items-start gap-1.5 [overflow-wrap:anywhere]"
                          style={{ color: ok ? 'var(--badge-success-fg)' : 'var(--badge-warning-fg)' }}
                        >
                          <Icono nombre={ok ? 'check' : 'alerta'} className="mt-0.5 h-3.5 w-3.5 shrink-0" />
                          {t.resultadoLicencia === 'adjuntada'
                            ? TEXTO_RESULTADO_ADJUNTADA
                            : t.resultadoLicencia === 'reemplazada'
                              ? TEXTO_RESULTADO_REEMPLAZADA
                              : motivoNoCargo(t)}
                        </span>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        </section>
      ) : null}
    </div>
  );
}
