'use client';

import { useCallback, useEffect, useState } from 'react';
import { Icono } from '@flit/ui/Icono';
import { VehicleLoader } from '@flit/ui/Loader';
import { Modal } from '@/components/atom/Modal';
import { InlineAlert } from '@/components/atom/InlineAlert';
import { SectionTabs, type SectionTab } from '@/components/atom/SectionTabs';
import {
  TABLA_CONTENEDOR_CELL_CLS,
  TABLA_CONTENEDOR_CELL_TITULO_CLS,
  TABLA_CONTENEDOR_ROW_CLS,
  TABLA_CONTENEDOR_TABLE_CLS,
  TABLA_CONTENEDOR_TBODY_CLS,
  TABLA_CONTENEDOR_THEAD_CLS,
  TABLA_CONTENEDOR_WRAP_CLS,
  TABLA_HEADER_BG,
  TABLA_HEADER_CELL_CLS,
  TABLA_HEADER_FG,
  TABLA_ROW_HOVER_CLS,
  TABLA_TARJETA_SUPERFICIE_CLS,
} from '@/components/atom/table-styles';
import { Placa } from '@flit/ui/Placa';
import { obtenerFuenteCargaDocumentos } from '@/lib/tramites/carga-documentos/fuente';
import { textoExcedidos, textoNoElegibles, tituloVentana } from '@/lib/tramites/carga-documentos/seleccion';
import {
  CONFIG_CARGA_DOCUMENTOS_POR_DEFECTO,
  type ConfigCargaDocumentos,
  type ItemFaltantes,
  type TramiteMarcado,
} from '@/lib/tramites/carga-documentos/tipos';

/**
 * Épica #14676 · HU 5.1 — ventana de la carga masiva de documentos entre trámites (paso de entrada).
 *
 * Modal normal (no lateral) con el título «Cargar documentos · N trámites», la ayuda de formatos y las
 * pestañas «Por trámite» / «Zip con plantilla». Aquí solo vive la entrada: la zona de suelta por fila
 * (HU 5.2), el zip y la plantilla (HU 5.3) y el análisis en segundo plano (HU 5.4) llegan después, por
 * eso «Analizar documentos» aparece deshabilitado. Es una pieza NUEVA y aparte: no usa ni modifica la
 * carga masiva de dentro del trámite (DocumentChecklist, BatchDropzone, BatchReviewPanel).
 *
 * Los faltantes salen de la fuente tipada (`fuente.ts`); hoy simulada, mañana el endpoint de la HU 1.2.
 */

export interface CargaDocumentosModalProps {
  open: boolean;
  onClose: () => void;
  /** Los que entran (ya elegibles y recortados al tope). */
  tramites: readonly TramiteMarcado[];
  /** Cuántos marcados quedaron fuera por su estado. */
  noElegibles: number;
  /** Cuántos elegibles sobran por pasar el tope de 100. */
  excedidos: number;
  /** Super Admin: compañía de la carga (se muestra fija). */
  companiaNombre?: string | null;
}

type EstadoFaltantes =
  | { estado: 'cargando' }
  | { estado: 'error' }
  | { estado: 'lleno'; items: ItemFaltantes[] };

type IdPestana = 'por-tramite' | 'zip';

function useFaltantes(ids: readonly string[], activo: boolean) {
  const [estado, setEstado] = useState<EstadoFaltantes>({ estado: 'cargando' });
  const [intento, setIntento] = useState(0);
  const clave = ids.join('|');

  useEffect(() => {
    if (!activo) return;
    const ctl = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect -- reinicia al abrir o reintentar
    setEstado({ estado: 'cargando' });
    obtenerFuenteCargaDocumentos()
      .obtenerFaltantes(clave ? clave.split('|') : [], ctl.signal)
      .then((r) => {
        if (!ctl.signal.aborted) setEstado({ estado: 'lleno', items: r.items });
      })
      .catch(() => {
        if (!ctl.signal.aborted) setEstado({ estado: 'error' });
      });
    return () => ctl.abort();
  }, [clave, activo, intento]);

  const reintentar = useCallback(() => setIntento((n) => n + 1), []);
  return { estado, reintentar };
}

function useConfig(activo: boolean): ConfigCargaDocumentos {
  const [config, setConfig] = useState<ConfigCargaDocumentos>(CONFIG_CARGA_DOCUMENTOS_POR_DEFECTO);
  useEffect(() => {
    if (!activo) return;
    let vivo = true;
    obtenerFuenteCargaDocumentos()
      .obtenerConfig()
      .then((c) => {
        if (vivo) setConfig(c);
      })
      .catch(() => {
        /* se queda con los valores por defecto del contrato */
      });
    return () => {
      vivo = false;
    };
  }, [activo]);
  return config;
}

const BORDE_FILA = { borderColor: 'var(--di-border)' } as const;

function ListaFaltan({ faltantes }: { faltantes: ItemFaltantes['faltantes'] }) {
  const [abierta, setAbierta] = useState(false);
  const cargables = faltantes.filter((f) => f.cargableEnLote);
  const bloqueados = faltantes.filter((f) => !f.cargableEnLote);
  if (cargables.length === 0 && bloqueados.length === 0) {
    return <span className="text-muted-foreground">Este trámite no tiene documentos pendientes.</span>;
  }
  const visibles = abierta ? cargables : cargables.slice(0, 4);
  const resto = cargables.length - 4;
  return (
    <div className="flex flex-col gap-1">
      {cargables.length > 0 ? (
        <p className="text-foreground">
          <span className="font-semibold">Faltan: </span>
          {visibles.map((f) => f.label).join(', ')}
          {resto > 0 ? (
            <>
              {' '}
              <button
                type="button"
                aria-expanded={abierta}
                onClick={() => setAbierta((v) => !v)}
                className="font-semibold text-flit-brand-ink underline-offset-2 hover:underline focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
              >
                {abierta ? 'ver menos' : `y ${resto} más`}
              </button>
            </>
          ) : null}
        </p>
      ) : null}
      {bloqueados.map((f) => (
        <p key={f.docTipo} className="text-muted-foreground">
          {f.motivoNoCargable ?? 'Se completa en el trámite.'}
        </p>
      ))}
    </div>
  );
}

function PestanaPorTramite({
  tramites,
  faltantes,
  onReintentar,
}: {
  tramites: readonly TramiteMarcado[];
  faltantes: EstadoFaltantes;
  onReintentar: () => void;
}) {
  if (faltantes.estado === 'cargando') {
    return <VehicleLoader label="Buscando lo que falta en tus trámites…" />;
  }
  if (faltantes.estado === 'error') {
    return (
      <div className="flex flex-col items-start gap-3">
        <InlineAlert tone="error" title="No se pudieron consultar los documentos pendientes">
          Revisa tu conexión e inténtalo de nuevo.
        </InlineAlert>
        <button
          type="button"
          onClick={onReintentar}
          className="rounded-lg border border-[var(--border-strong)] px-3 py-2 text-xs font-semibold text-foreground transition hover:bg-secondary focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand max-lg:min-h-11"
        >
          Reintentar
        </button>
      </div>
    );
  }
  const porId = new Map(faltantes.items.map((i) => [i.instanceId, i] as const));
  if (tramites.length === 0) {
    return <p className="text-sm text-muted-foreground">No hay trámites para cargar.</p>;
  }
  return (
    <div className={`${TABLA_TARJETA_SUPERFICIE_CLS} ${TABLA_CONTENEDOR_WRAP_CLS} overflow-x-auto`}>
      <table className={`w-full border-separate border-spacing-y-0 text-left text-xs ${TABLA_CONTENEDOR_TABLE_CLS}`}>
        <caption className="sr-only">Trámites de la carga y los documentos que les faltan</caption>
        <thead className={TABLA_CONTENEDOR_THEAD_CLS}>
          <tr>
            {['ID', 'Placa', 'Tipo', 'Faltan'].map((col) => (
              <th
                key={col}
                scope="col"
                className={TABLA_HEADER_CELL_CLS}
                style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
              >
                {col}
              </th>
            ))}
          </tr>
        </thead>
        <tbody className={TABLA_CONTENEDOR_TBODY_CLS}>
          {tramites.map((t) => {
            const item = porId.get(t.id);
            return (
              <tr key={t.id} className={`align-top ${TABLA_ROW_HOVER_CLS} ${TABLA_CONTENEDOR_ROW_CLS}`}>
                <td
                  data-label="ID"
                  className={`border-y px-3.5 py-3 font-bold text-foreground ${TABLA_CONTENEDOR_CELL_CLS} ${TABLA_CONTENEDOR_CELL_TITULO_CLS}`}
                  style={BORDE_FILA}
                >
                  {t.referenceNumber}
                </td>
                <td data-label="Placa" className={`border-y px-3.5 py-3 ${TABLA_CONTENEDOR_CELL_CLS}`} style={BORDE_FILA}>
                  {t.placa ? <Placa placa={t.placa} /> : <span className="text-muted-foreground">—</span>}
                </td>
                <td data-label="Tipo" className={`border-y px-3.5 py-3 text-foreground ${TABLA_CONTENEDOR_CELL_CLS}`} style={BORDE_FILA}>
                  {t.tipoNombre ?? '—'}
                  {t.estado === 'subsanacion' ? (
                    <span className="ml-1.5 font-semibold text-muted-foreground">· Subsanación</span>
                  ) : null}
                </td>
                <td data-label="Faltan" className={`border-y px-3.5 py-3 ${TABLA_CONTENEDOR_CELL_CLS}`} style={BORDE_FILA}>
                  {item ? <ListaFaltan faltantes={item.faltantes} /> : <span className="text-muted-foreground">—</span>}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}

function PestanaZip({ total }: { total: number }) {
  return (
    <div className="flex flex-col gap-3 text-sm text-foreground">
      <ol className="list-decimal space-y-1 pl-5">
        <li>Descarga la plantilla: una carpeta por trámite seleccionado ({total}).</li>
        <li>Pon cada archivo en su carpeta, con el nombre sugerido en faltantes.txt.</li>
        <li>Sube el zip completo.</li>
      </ol>
      <p className="text-xs text-muted-foreground">
        Solo cuenta el ID de la carpeta (por ejemplo FT1-0000101); la placa es de ayuda. Si cambias el ID, el
        documento se asigna en la revisión.
      </p>
    </div>
  );
}

export function CargaDocumentosModal({
  open,
  onClose,
  tramites,
  noElegibles,
  excedidos,
  companiaNombre,
}: CargaDocumentosModalProps) {
  const [pestana, setPestana] = useState<IdPestana>('por-tramite');
  const ids = tramites.map((t) => t.id);
  const { estado, reintentar } = useFaltantes(ids, open);
  const config = useConfig(open);
  const n = tramites.length;

  const tabs: SectionTab<IdPestana>[] = [
    {
      id: 'por-tramite',
      label: 'Por trámite',
      content: <PestanaPorTramite tramites={tramites} faltantes={estado} onReintentar={reintentar} />,
    },
    { id: 'zip', label: 'Zip con plantilla', content: <PestanaZip total={n} /> },
  ];

  return (
    <Modal
      open={open}
      onClose={onClose}
      title={tituloVentana(n)}
      icono="nube-subir"
      size="xl"
      description={
        <>
          PDF, JPG o PNG · hasta {config.maxAdjuntoMb} MB por archivo
          {companiaNombre ? (
            <span className="mt-0.5 block font-semibold">Compañía: {companiaNombre}</span>
          ) : null}
        </>
      }
      footer={
        <div className="flex flex-wrap items-center justify-between gap-3">
          <p className="text-xs text-muted-foreground">Suelta al menos un archivo para continuar.</p>
          <div className="flex gap-2">
            <button
              type="button"
              onClick={onClose}
              className="rounded-lg border border-[var(--border-strong)] px-4 py-2 text-sm font-semibold text-foreground transition hover:bg-secondary focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand max-lg:min-h-11"
            >
              Volver
            </button>
            <button
              type="button"
              disabled
              aria-disabled="true"
              className="inline-flex items-center gap-1.5 rounded-lg bg-flit-brand px-4 py-2 text-sm font-semibold text-white opacity-50 cursor-not-allowed max-lg:min-h-11"
            >
              <Icono nombre="nube-subir" className="h-4 w-4" />
              Analizar documentos
            </button>
          </div>
        </div>
      }
    >
      <div className="flex flex-col gap-4 pb-2">
        {noElegibles > 0 ? (
          <InlineAlert tone="warning" compact>
            {textoNoElegibles(noElegibles)}
          </InlineAlert>
        ) : null}
        {excedidos > 0 ? (
          <InlineAlert tone="warning" compact>
            <span>{textoExcedidos()} </span>
            <button
              type="button"
              onClick={() => setPestana('zip')}
              className="font-semibold underline underline-offset-2 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
            >
              Ir al zip
            </button>
          </InlineAlert>
        ) : null}
        <SectionTabs tabs={tabs} active={pestana} onChange={setPestana} ariaLabel="Forma de cargar los documentos" />
      </div>
    </Modal>
  );
}
