'use client';

import { useId, useMemo } from 'react';
import { Button } from '@flit/ui/Button';
import { parsearLote, resumenCabecera } from '@/lib/tramites/envio-ot-masivo/parser';
import { CAMPO_CLS, TARJETA_CLS, TEXTO_SECUNDARIO_CLS, TITULO_SECCION_CLS } from './estilos';

export interface PasoPegarProps {
  texto: string;
  onTextoChange: (texto: string) => void;
  onCancelar: () => void;
  onVistaPrevia: () => void;
  cargando: boolean;
  /** Mensaje de error devuelto por el servidor al pedir la vista previa. */
  errorServidor: string | null;
}

/** Paso 1 — pegar el lote que armó FLITO, con validación inmediata de la cabecera. */
export function PasoPegar({ texto, onTextoChange, onCancelar, onVistaPrevia, cargando, errorServidor }: PasoPegarProps) {
  const areaId = useId();
  const estadoId = useId();
  const resultado = useMemo(() => parsearLote(texto), [texto]);
  const vacio = texto.trim() === '';
  const valido = resultado.ok;

  return (
    <div className="grid gap-4 lg:grid-cols-[minmax(0,2fr)_minmax(0,1fr)]">
      <section className={TARJETA_CLS} aria-labelledby={`${areaId}-t`}>
        <h2 id={`${areaId}-t`} className={TITULO_SECCION_CLS}>
          1. Pega el lote
        </h2>
        <label htmlFor={areaId} className="mt-3 block text-sm font-semibold text-[color:var(--di-text-primary)]">
          Lote armado por FLITO
        </label>
        <textarea
          id={areaId}
          value={texto}
          onChange={(e) => onTextoChange(e.target.value)}
          rows={12}
          spellCheck={false}
          autoComplete="off"
          aria-describedby={estadoId}
          aria-invalid={!vacio && !valido}
          placeholder={'LOTE LT-0001 · destino=entregado · n=2\n<identificador>⇥<radicado>\n<identificador>⇥<radicado>'}
          className={`${CAMPO_CLS} mt-1 font-mono`}
          data-testid="envio-ot-masivo-texto"
        />
        <div id={estadoId} role="status" aria-live="polite" className="mt-2 min-h-6 text-sm" data-testid="envio-ot-masivo-estado">
          {vacio ? (
            <span className={TEXTO_SECUNDARIO_CLS}>Pega el texto completo, con su cabecera y una línea por trámite.</span>
          ) : resultado.ok ? (
            <span className="font-semibold text-[color:var(--badge-success-fg)]">{resumenCabecera(resultado)}</span>
          ) : (
            <span className="font-semibold text-[color:var(--badge-danger-fg)]">{resultado.error.mensaje}</span>
          )}
        </div>
        {errorServidor && (
          <p role="alert" className="mt-2 text-sm font-semibold text-[color:var(--badge-danger-fg)]">
            {errorServidor}
          </p>
        )}
        <div className="mt-4 flex flex-wrap justify-end gap-3">
          <Button variant="secondary" onClick={onCancelar}>
            Cancelar
          </Button>
          <Button variant="primary" disabled={!valido} cargando={cargando} onClick={onVistaPrevia} data-testid="envio-ot-masivo-previa">
            Ver vista previa
          </Button>
        </div>
      </section>

      <aside className={TARJETA_CLS} aria-label="Formato y alcance del cambio masivo">
        <h2 className={TITULO_SECCION_CLS}>Formato del lote</h2>
        <pre className="mt-2 overflow-x-auto rounded-[9px] bg-[var(--kit-fondo)] p-3 font-mono text-xs text-[color:var(--di-text-primary)]">
          {'LOTE <clave> · destino=entregado · n=<N>\n<identificador>⇥<radicado>\n…'}
        </pre>
        <h2 className={`${TITULO_SECCION_CLS} mt-4`}>Qué hace y qué no</h2>
        <ul className={`${TEXTO_SECUNDARIO_CLS} mt-2 list-disc space-y-1.5 pl-5`}>
          <li>Solo pasa trámites de «asignado» a «entregado», con la misma lógica de «Enviar al OT».</li>
          <li>No devuelve estados: lo que ya avanzó no se revierte.</li>
          <li>La vista previa no consulta el RUNT ni envía correos.</li>
          <li>No hay tope de trámites: se aplica en segundo plano.</li>
          <li>Si un trámite pierde una firma antes de procesarse, se avisa a la parte como en el envío individual.</li>
        </ul>
      </aside>
    </div>
  );
}
