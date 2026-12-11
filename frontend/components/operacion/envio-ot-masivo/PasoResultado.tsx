'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { Button } from '@flit/ui/Button';
import { BarraProgreso } from '@flit/ui/BarraProgreso';
import { StatusBadge, type StatusBadgeTone } from '@/components/atom/StatusBadge';
import { Pagination } from '@/components/atom/Pagination';
import { UiStateBoundary } from '@/components/admin/UiStateBoundary';
import {
  TABLA_HEADER_BG,
  TABLA_HEADER_CELL_CLS,
  TABLA_HEADER_FG,
  TABLA_TARJETA_SUPERFICIE_CLS,
} from '@/components/atom/table-styles';
import {
  envioOtMasivoClient,
  type ItemsLotePagina,
  type LoteEstado,
  type ResultadoItem,
} from '@/lib/api/envio-ot-masivo-client';
import { abreviarId } from '@/lib/tramites/envio-ot-masivo/parser';
import { CAMPO_CLS, TARJETA_CLS, TEXTO_SECUNDARIO_CLS } from './estilos';

export const POLLING_MS = 3000;

const ETIQUETA_ESTADO: Record<LoteEstado['estado'], string> = {
  en_cola: 'En cola',
  en_proceso: 'En proceso',
  terminado: 'Terminado',
};

const RESULTADOS: Record<ResultadoItem, { etiqueta: string; tono: StatusBadgeTone }> = {
  pendiente: { etiqueta: 'Pendiente', tono: 'neutral' },
  entregado: { etiqueta: 'Entregado', tono: 'success' },
  entregado_advertencia: { etiqueta: 'Entregado con advertencia de SOAT', tono: 'warning' },
  fallido: { etiqueta: 'Fallido', tono: 'danger' },
  omitido: { etiqueta: 'Omitido', tono: 'info' },
};

export interface PasoResultadoProps {
  batchId: string;
  yaExistia: boolean;
  esSuperAdmin?: boolean;
  onVolverATramites: () => void;
  /** Intervalo del polling; inyectable para pruebas. */
  intervaloMs?: number;
}

/** Paso 3 — avance del lote con polling hasta terminar y tabla de ítems paginada por servidor. */
export function PasoResultado({ batchId, yaExistia, esSuperAdmin = false, onVolverATramites, intervaloMs = POLLING_MS }: PasoResultadoProps) {
  const [lote, setLote] = useState<LoteEstado | null>(null);
  const [errorLote, setErrorLote] = useState<string | null>(null);
  const [reintentando, setReintentando] = useState(false);
  const [errorReintento, setErrorReintento] = useState<string | null>(null);

  const [filtro, setFiltro] = useState<ResultadoItem | ''>('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(25);
  const [items, setItems] = useState<ItemsLotePagina | null>(null);
  const [errorItems, setErrorItems] = useState<string | null>(null);
  const [cargandoItems, setCargandoItems] = useState(true);
  const [recarga, setRecarga] = useState(0);

  const terminado = lote?.estado === 'terminado';
  const sigue = useRef(true);

  const cargarLote = useCallback(async () => {
    try {
      const l = await envioOtMasivoClient.obtenerLote(batchId);
      if (!sigue.current) return;
      setLote(l);
      setErrorLote(null);
    } catch (e) {
      if (!sigue.current) return;
      setErrorLote(e instanceof Error ? e.message : 'No se pudo consultar el lote.');
    }
  }, [batchId]);

  useEffect(() => {
    sigue.current = true;
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga inicial del lote
    void cargarLote();
    return () => {
      sigue.current = false;
    };
  }, [cargarLote, recarga]);

  // Polling mientras el lote no esté terminado.
  useEffect(() => {
    if (!lote || terminado) return;
    const t = setInterval(() => void cargarLote(), intervaloMs);
    return () => clearInterval(t);
  }, [lote, terminado, cargarLote, intervaloMs]);

  const procesados = lote ? lote.total - lote.pendientes : 0;
  // Los ítems se recargan con cada cambio de avance (y al terminar).
  const marca = lote ? `${lote.estado}:${lote.pendientes}:${lote.fallidos}` : '';
  useEffect(() => {
    if (!lote) return;
    let activo = true;
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga de datos del servidor
    setCargandoItems(true);
    envioOtMasivoClient
      .listarItems(batchId, { page, pageSize, resultado: filtro })
      .then((r) => {
        if (!activo) return;
        setItems(r);
        setErrorItems(null);
      })
      .catch((e: unknown) => {
        if (activo) setErrorItems(e instanceof Error ? e.message : 'No se pudieron cargar los ítems.');
      })
      .finally(() => {
        if (activo) setCargandoItems(false);
      });
    return () => {
      activo = false;
    };
    // `lote` se resume en `marca` para no recargar en cada tick sin cambios.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [batchId, page, pageSize, filtro, marca, recarga]);

  const reintentar = async () => {
    setReintentando(true);
    setErrorReintento(null);
    try {
      await envioOtMasivoClient.reintentarFallidos(batchId);
      setLote(null);
      setRecarga((n) => n + 1);
    } catch (e) {
      setErrorReintento(e instanceof Error ? e.message : 'No se pudo reintentar.');
    } finally {
      setReintentando(false);
    }
  };

  if (!lote) {
    return (
      <UiStateBoundary
        status={errorLote ? 'error' : 'loading'}
        errorMessage={errorLote ?? undefined}
        onRetry={() => setRecarga((n) => n + 1)}
      >
        {null}
      </UiStateBoundary>
    );
  }

  const contadores: Array<{ clave: string; etiqueta: string; valor: number }> = [
    { clave: 'entregados', etiqueta: 'Entregados', valor: lote.entregados },
    { clave: 'advertencia', etiqueta: 'Entregados con advertencia de SOAT', valor: lote.entregadosConAdvertencia },
    { clave: 'fallidos', etiqueta: 'Fallidos', valor: lote.fallidos },
    { clave: 'pendientes', etiqueta: 'Pendientes', valor: lote.pendientes },
    { clave: 'omitidos', etiqueta: 'Omitidos', valor: lote.omitidos },
  ];

  const estadoItems = errorItems ? 'error' : cargandoItems && !items ? 'loading' : !items || items.items.length === 0 ? 'empty' : 'ready';

  return (
    <div className="flex flex-col gap-4">
      {yaExistia && (
        <p role="status" className={`${TARJETA_CLS} font-semibold text-[color:var(--di-text-primary)]`} data-testid="lote-ya-aplicado">
          Este lote ya se había aplicado. Aquí está su resultado.
        </p>
      )}

      <section className={TARJETA_CLS} aria-label="Estado del lote">
        <div className="flex flex-wrap items-center gap-3">
          <h2 className="text-base font-semibold text-[color:var(--di-text-primary)]">Lote {lote.clave}</h2>
          <StatusBadge label={ETIQUETA_ESTADO[lote.estado]} tone={terminado ? 'success' : 'info'} />
        </div>
        <div className="mt-3" role="status" aria-live="polite">
          <BarraProgreso
            etiqueta="Avance del lote"
            valor={procesados}
            maximo={lote.total}
            textoValor={`${procesados} de ${lote.total} trámites procesados`}
          />
          <p className={`${TEXTO_SECUNDARIO_CLS} mt-1`}>
            {procesados} de {lote.total} procesados
          </p>
        </div>
        {errorLote && (
          <p role="alert" className="mt-2 text-sm font-semibold text-[color:var(--badge-danger-fg)]">
            No se pudo actualizar el avance: {errorLote}
          </p>
        )}
        <p className={`${TEXTO_SECUNDARIO_CLS} mt-2`}>Puedes salir de esta pantalla: el resultado queda guardado.</p>

        <ul aria-label="Contadores del lote" className="mt-4 grid grid-cols-2 gap-3 md:grid-cols-3 xl:grid-cols-5">
          {contadores.map((c) => (
            <li key={c.clave} className="rounded-[9px] border border-[color:var(--di-border)] p-3" data-testid={`contador-${c.clave}`}>
              <p className={TEXTO_SECUNDARIO_CLS}>{c.etiqueta}</p>
              <p className="mt-1 text-2xl font-semibold text-[color:var(--di-text-primary)]">{c.valor}</p>
            </li>
          ))}
        </ul>
      </section>

      <section className="flex flex-col gap-3" aria-label="Resultado por trámite">
        <div className="flex flex-wrap items-end justify-between gap-3">
          <div className="min-w-60">
            <label htmlFor="envio-ot-filtro" className="block text-sm font-semibold text-[color:var(--di-text-primary)]">
              Filtrar por resultado
            </label>
            <select
              id="envio-ot-filtro"
              value={filtro}
              onChange={(e) => {
                setFiltro(e.target.value as ResultadoItem | '');
                setPage(1);
              }}
              className={`${CAMPO_CLS} mt-1 min-h-11`}
            >
              <option value="">Todos</option>
              {(Object.keys(RESULTADOS) as ResultadoItem[]).map((r) => (
                <option key={r} value={r}>
                  {RESULTADOS[r].etiqueta}
                </option>
              ))}
            </select>
          </div>
          {lote.fallidos > 0 && (
            <Button variant="alerta" cargando={reintentando} onClick={() => void reintentar()} data-testid="envio-ot-reintentar">
              {`Reintentar fallidos (${lote.fallidos})`}
            </Button>
          )}
        </div>
        {errorReintento && (
          <p role="alert" className="text-sm font-semibold text-[color:var(--badge-danger-fg)]">
            {errorReintento}
          </p>
        )}

        <UiStateBoundary
          status={estadoItems}
          emptyMessage={filtro ? 'Ningún trámite tiene ese resultado todavía.' : 'Aún no hay resultados para mostrar.'}
          errorMessage={errorItems ?? undefined}
          onRetry={() => setRecarga((n) => n + 1)}
        >
          {items && (
            <div className={TABLA_TARJETA_SUPERFICIE_CLS}>
              <div className="overflow-x-auto">
                <table aria-label="Resultado del lote por trámite" className="w-full min-w-[760px] border-collapse text-sm">
                  <thead>
                    <tr>
                      {[...(esSuperAdmin ? ['Compañía'] : []), '#', 'Radicado', 'Identificador', 'Resultado', 'Detalle'].map((h) => (
                        <th key={h} scope="col" className={TABLA_HEADER_CELL_CLS} style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}>
                          {h}
                        </th>
                      ))}
                    </tr>
                  </thead>
                  <tbody>
                    {items.items.map((it) => {
                      const r = RESULTADOS[it.resultado];
                      return (
                        <tr key={`${it.linea}-${it.procedureInstanceId}`} className="border-t border-[color:var(--di-border)]">
                          {esSuperAdmin && <td className="px-3.5 py-2.5">{it.compania ?? '—'}</td>}
                          <td className="px-3.5 py-2.5">{it.linea}</td>
                          <td className="px-3.5 py-2.5 font-semibold">{it.radicado}</td>
                          <td className="px-3.5 py-2.5 font-mono text-xs" title={it.procedureInstanceId}>
                            {abreviarId(it.procedureInstanceId)}
                          </td>
                          <td className="px-3.5 py-2.5">
                            <StatusBadge label={r?.etiqueta ?? it.resultado} tone={r?.tono ?? 'neutral'} />
                          </td>
                          <td className="px-3.5 py-2.5">{it.detalle ?? it.codigo ?? '—'}</td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>
              <Pagination
                page={items.page}
                pageSize={items.pageSize}
                totalCount={items.totalCount}
                onPageChange={setPage}
                onPageSizeChange={(n) => {
                  setPageSize(n);
                  setPage(1);
                }}
                ariaLabel="Paginación del resultado"
                noun="trámites"
                className="p-3"
              />
            </div>
          )}
        </UiStateBoundary>
      </section>

      <div className="flex justify-end">
        <Button variant="secondary" onClick={onVolverATramites}>
          Volver a trámites
        </Button>
      </div>
    </div>
  );
}

