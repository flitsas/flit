'use client';

import { memo, useId } from 'react';
import { StatusBadge } from '@/components/atom/StatusBadge';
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
  hrefTramite,
  lineasFaltantes,
  TEXTO_SIN_OBLIGATORIOS_PENDIENTES,
  TITULO_FALTANTES,
  TITULO_NO_CARGARON,
  textoMotivo,
  type ArchivoResultado,
  type TramiteResultado,
} from '@/lib/tramites/carga-documentos/resultado';

/**
 * Épica #14676 · HU 5.7 — las dos tablas del resultado, con el modelo de Trámites (`@flit/ui/table-styles`, sin tarjeta
 * blanca alrededor): «No se cargaron» (Trámite · Archivo · Motivo · Acciones) y «Lo que le sigue faltando a cada trámite»
 * (Trámite · Cargados · Faltan). Cada tabla lleva `<caption>` y encabezados `scope="col"`; en 375 px cada fila pasa a tarjeta.
 */

/** Nota bajo un valor: 12 px con tinta terciaria (AA). `TABLA_CELDA_SECUNDARIA_CLS` (10 px a 55 %) no cumple y es global. */
const NOTA_LEGIBLE_CLS = "text-xs text-[color:var(--di-text-tertiary)]";
const TH = `${TABLA_HEADER_CELL_CLS}`;
// Todas las celdas centradas en vertical: el enlace del trámite mide 44 px (área táctil) y con `align-top` quedaba más
// abajo que las cifras y los faltantes de su misma fila.
const TD = `px-3.5 py-2.5 align-middle text-sm ${TABLA_MOVIL_CELL_CLS}`;
const TD_TITULO = `${TD} ${TABLA_MOVIL_CELL_TITULO_CLS}`;
const ENLACE =
  'inline-flex min-h-11 items-center font-semibold text-flit-brand underline underline-offset-2 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand';

const etiquetaTramite = (t: { tramiteId: string | null; placa: string | null }): string =>
  t.tramiteId ? (t.placa ? `${t.tramiteId} · ${t.placa}` : t.tramiteId) : 'Sin trámite';

function Cabecera({ columnas }: { columnas: string[] }) {
  return (
    <thead className={TABLA_MOVIL_THEAD_CLS}>
      <tr>
        {columnas.map((c) => (
          <th key={c} scope="col" className={TH} style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}>
            {c}
          </th>
        ))}
      </tr>
    </thead>
  );
}

const FilaNoCargado = memo(function FilaNoCargado({ a, sinEnlaces }: { a: ArchivoResultado; sinEnlaces: boolean }) {
  return (
    <tr className={`${TABLA_ROW_HOVER_CLS} ${TABLA_MOVIL_ROW_CLS}`} data-testid="fila-no-cargado">
      <td className={TD_TITULO} data-label="Trámite">
        <span className="font-semibold">{etiquetaTramite(a)}</span>
      </td>
      <td className={TD} data-label="Archivo">
        <span className="[overflow-wrap:anywhere]">{a.nombre}</span>
        {a.docTipoEtiqueta ? (
          <span className={`block ${NOTA_LEGIBLE_CLS}`}>{a.docTipoEtiqueta}</span>
        ) : null}
      </td>
      <td className={TD} data-label="Motivo">
        <span className="[overflow-wrap:anywhere]">{textoMotivo(a)}</span>
      </td>
      <td className={TD} data-label="Acciones">
        {a.instanceId && !sinEnlaces ? (
          <a
            href={hrefTramite(a.instanceId)}
            target="_blank"
            rel="noopener noreferrer"
            className={ENLACE}
          >
            Abrir trámite
            <span className="sr-only"> {etiquetaTramite(a)} (se abre en otra pestaña)</span>
          </a>
        ) : (
          <span aria-hidden="true">—</span>
        )}
      </td>
    </tr>
  );
});

export function TablaNoCargados({ archivos, sinEnlaces = false }: { archivos: readonly ArchivoResultado[]; sinEnlaces?: boolean }) {
  const id = useId();
  return (
    <section aria-labelledby={id} data-testid="tabla-no-cargados" className="flex flex-col gap-2">
      <h3 id={id} className="m-0 text-base font-bold text-[color:var(--di-heading)]">
        {TITULO_NO_CARGARON}
      </h3>
      <div className={TABLA_TARJETA_CLS}>
        <table className={`w-full border-collapse text-left ${TABLA_MOVIL_TABLE_CLS}`} aria-labelledby={id}>
          <Cabecera columnas={['Trámite', 'Archivo', 'Motivo', 'Acciones']} />
          <tbody className={TABLA_MOVIL_TBODY_CLS}>
            {archivos.map((a) => (
              <FilaNoCargado key={a.archivoId || a.nombre} a={a} sinEnlaces={sinEnlaces} />
            ))}
          </tbody>
        </table>
      </div>
    </section>
  );
}

const FilaFaltantes = memo(function FilaFaltantes({ t, sinEnlaces }: { t: TramiteResultado; sinEnlaces: boolean }) {
  const lineas = lineasFaltantes(t);
  const obligatorios = lineas.filter((l) => !l.opcional);
  const opcionales = lineas.filter((l) => l.opcional);
  const completo = t.situacion === 'completo';
  return (
    <tr className={`${TABLA_ROW_HOVER_CLS} ${TABLA_MOVIL_ROW_CLS}`} data-testid="fila-faltantes">
      <td className={TD_TITULO} data-label="Trámite">
        {sinEnlaces ? (
          <span className="font-semibold">{etiquetaTramite(t)}</span>
        ) : (
          <a href={hrefTramite(t.instanceId)} target="_blank" rel="noopener noreferrer" className={ENLACE}>
            {etiquetaTramite(t)}
            <span className="sr-only"> (se abre en otra pestaña)</span>
          </a>
        )}
      </td>
      <td className={`${TD} tabular-nums`} data-label="Cargados">
        {t.cargados.toLocaleString('es-CO')}
        {t.noCargados > 0 ? (
          <span className={`block ${NOTA_LEGIBLE_CLS}`}>{t.noCargados} no cargados</span>
        ) : null}
      </td>
      <td className={TD} data-label="Faltan">
        {completo ? (
          <StatusBadge tone="success" label="Completo" />
        ) : t.situacion === 'no_editable' ? (
          <span>{t.situacionTexto || 'El trámite ya no admite cambios.'}</span>
        ) : obligatorios.length === 0 ? (
          <span>{t.situacionTexto || TEXTO_SIN_OBLIGATORIOS_PENDIENTES}</span>
        ) : (
          <ul className="m-0 list-none space-y-0.5 p-0">
            {obligatorios.map((l) => (
              <li key={l.clave}>{l.texto}</li>
            ))}
          </ul>
        )}
        {opcionales.length > 0 && !completo ? (
          <span className={`mt-1 block ${NOTA_LEGIBLE_CLS}`}>
            Opcionales: {opcionales.map((l) => l.texto).join(', ')}
          </span>
        ) : null}
      </td>
    </tr>
  );
});

export function TablaFaltantes({ tramites, sinEnlaces = false }: { tramites: readonly TramiteResultado[]; sinEnlaces?: boolean }) {
  const id = useId();
  return (
    <section aria-labelledby={id} data-testid="tabla-faltantes" className="flex flex-col gap-2">
      <h3 id={id} className="m-0 text-base font-bold text-[color:var(--di-heading)]">
        {TITULO_FALTANTES}
      </h3>
      <div className={TABLA_TARJETA_CLS}>
        <table className={`w-full border-collapse text-left ${TABLA_MOVIL_TABLE_CLS}`} aria-labelledby={id}>
          <Cabecera columnas={['Trámite', 'Cargados', 'Faltan']} />
          <tbody className={TABLA_MOVIL_TBODY_CLS}>
            {tramites.map((t) => (
              <FilaFaltantes key={t.instanceId} t={t} sinEnlaces={sinEnlaces} />
            ))}
          </tbody>
        </table>
      </div>
    </section>
  );
}
