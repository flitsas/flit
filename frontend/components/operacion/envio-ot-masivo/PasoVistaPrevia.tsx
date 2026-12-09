'use client';

import { useMemo, useState } from 'react';
import { Button } from '@flit/ui/Button';
import { StatusBadge, type StatusBadgeTone } from '@/components/atom/StatusBadge';
import { Pagination } from '@/components/atom/Pagination';
import { EstadoVacio } from '@flit/ui/EstadoVacio';
import {
  TABLA_HEADER_BG,
  TABLA_HEADER_CELL_CLS,
  TABLA_HEADER_FG,
  TABLA_TARJETA_SUPERFICIE_CLS,
} from '@/components/atom/table-styles';
import type { VeredictoItem, VistaPreviaLote } from '@/lib/api/envio-ot-masivo-client';
import { abreviarId } from '@/lib/tramites/envio-ot-masivo/parser';
import { TARJETA_CLS, TEXTO_SECUNDARIO_CLS } from './estilos';

/** Para un usuario de compañía «no encontrado» cubre «no existe» y «es de otra compañía», sin distinguirlos. */
export function etiquetaVeredicto(v: VeredictoItem, esSuperAdmin: boolean): string {
  if (v === 'no_encontrado' && !esSuperAdmin) return 'No encontrado en tu compañía';
  return VEREDICTOS[v]?.etiqueta ?? v;
}

export const VEREDICTOS: Record<VeredictoItem, { etiqueta: string; tono: StatusBadgeTone }> = {
  listo: { etiqueta: 'Listo', tono: 'success' },
  ya_entregado: { etiqueta: 'Ya entregado', tono: 'info' },
  no_asignado: { etiqueta: 'No está en asignado', tono: 'warning' },
  firma_pendiente: { etiqueta: 'Firma pendiente', tono: 'warning' },
  no_encontrado: { etiqueta: 'No encontrado', tono: 'danger' },
  radicado_no_coincide: { etiqueta: 'Radicado no coincide', tono: 'danger' },
};

export interface PasoVistaPreviaProps {
  vista: VistaPreviaLote;
  onVolver: () => void;
  onEnviar: () => void;
  enviando: boolean;
  esSuperAdmin?: boolean;
  errorServidor: string | null;
}

/** Paso 2 — vista previa de solo lectura: resumen por veredicto y tabla paginada en cliente. */
export function PasoVistaPrevia({ vista, onVolver, onEnviar, enviando, esSuperAdmin = false, errorServidor }: PasoVistaPreviaProps) {
  const { resumen, items } = vista;
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(50);
  const pagina = useMemo(() => items.slice((page - 1) * pageSize, page * pageSize), [items, page, pageSize]);

  const tarjetas: Array<{ clave: string; etiqueta: string; valor: number }> = [
    { clave: 'listo', etiqueta: 'Listos', valor: resumen.listo },
    { clave: 'yaEntregado', etiqueta: 'Ya entregado', valor: resumen.yaEntregado },
    { clave: 'noAsignado', etiqueta: 'No está en asignado', valor: resumen.noAsignado },
    { clave: 'firmaPendiente', etiqueta: 'Firma pendiente', valor: resumen.firmaPendiente },
    { clave: 'noEncontrado', etiqueta: esSuperAdmin ? 'No encontrado / radicado no coincide' : 'No encontrado en tu compañía / radicado no coincide', valor: resumen.noEncontrado + resumen.radicadoNoCoincide },
  ];

  return (
    <div className="flex flex-col gap-4">
      <p role="note" className={`${TARJETA_CLS} ${TEXTO_SECUNDARIO_CLS}`}>
        Revisión de solo lectura: ningún trámite cambió de estado, no se consultó el RUNT y no se envió ningún correo.
        Lote <strong>{vista.lote.clave}</strong> · destino {vista.lote.destino} · {vista.lote.lineas} de {vista.lote.declarados} declaradas.
      </p>

      <ul aria-label="Resumen de la vista previa" className="grid grid-cols-2 gap-3 md:grid-cols-3 xl:grid-cols-5">
        {tarjetas.map((t) => (
          <li key={t.clave} className="rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4" data-testid={`resumen-${t.clave}`}>
            <p className={TEXTO_SECUNDARIO_CLS}>{t.etiqueta}</p>
            <p className="mt-1 text-2xl font-semibold text-[color:var(--di-text-primary)]">{t.valor}</p>
          </li>
        ))}
      </ul>

      {items.length === 0 ? (
        <EstadoVacio titulo="El lote no trae trámites" mensaje="Vuelve a editar el texto y pega al menos una línea." />
      ) : (
        <div className={TABLA_TARJETA_SUPERFICIE_CLS}>
          <div className="overflow-x-auto">
            <table aria-label="Vista previa del lote" className="w-full min-w-[760px] border-collapse text-sm">
              <thead>
                <tr>
                  {[...(esSuperAdmin ? ['Compañía'] : []), '#', 'Radicado', 'Identificador', 'Estado actual', 'Veredicto', 'Detalle'].map((h) => (
                    <th key={h} scope="col" className={TABLA_HEADER_CELL_CLS} style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}>
                      {h}
                    </th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {pagina.map((it) => {
                  const v = VEREDICTOS[it.veredicto];
                  return (
                    <tr key={`${it.linea}-${it.procedureInstanceId}`} className="border-t border-[color:var(--di-border)]">
                      {esSuperAdmin && <td className="px-3.5 py-2.5">{it.compania ?? '—'}</td>}
                      <td className="px-3.5 py-2.5">{it.linea}</td>
                      <td className="px-3.5 py-2.5 font-semibold">{it.radicado}</td>
                      <td className="px-3.5 py-2.5 font-mono text-xs" title={it.procedureInstanceId}>
                        {abreviarId(it.procedureInstanceId)}
                      </td>
                      <td className="px-3.5 py-2.5">{it.estadoActual ?? '—'}</td>
                      <td className="px-3.5 py-2.5">
                        <StatusBadge label={etiquetaVeredicto(it.veredicto, esSuperAdmin)} tone={v?.tono ?? 'neutral'} />
                      </td>
                      <td className="px-3.5 py-2.5">{it.detalle ?? '—'}</td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
          <Pagination
            page={page}
            pageSize={pageSize}
            totalCount={items.length}
            onPageChange={setPage}
            onPageSizeChange={(n) => {
              setPageSize(n);
              setPage(1);
            }}
            ariaLabel="Paginación de la vista previa"
            noun="trámites"
            className="p-3"
          />
        </div>
      )}

      {errorServidor && (
        <p role="alert" className="text-sm font-semibold text-[color:var(--badge-danger-fg)]">
          {errorServidor}
        </p>
      )}
      <div className="flex flex-wrap justify-end gap-3">
        <Button variant="secondary" onClick={onVolver}>
          Volver a editar
        </Button>
        <Button variant="primary" disabled={resumen.listo === 0} cargando={enviando} onClick={onEnviar} data-testid="envio-ot-masivo-enviar">
          {`Enviar ${resumen.listo} ${resumen.listo === 1 ? 'trámite' : 'trámites'} al OT`}
        </Button>
      </div>
    </div>
  );
}
