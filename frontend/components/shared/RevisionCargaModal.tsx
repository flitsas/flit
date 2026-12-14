'use client';

import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Modal } from '@/components/atom/Modal';
import { Button } from '@flit/ui/Button';
import { InlineAlert } from '@flit/ui/InlineAlert';
import { VehicleLoader } from '@flit/ui/Loader';
import { useRegionVivaLista } from '@flit/ui/useRegionViva';
import { useRevisionLote } from '@/hooks/useRevisionLote';
import {
  AYUDA_REVISION,
  estaSinAsignar,
  TEXTO_ABRIENDO,
  TEXTO_CANCELAR_CUERPO,
  TEXTO_CANCELAR_TITULO,
  TEXTO_GUARDADO,
  TEXTO_GUARDANDO,
  TEXTO_OCR_APAGADO,
  TEXTO_SIN_ARCHIVOS,
  textoBotonCargar,
  textoMarcados,
  textoReemplazos,
  TITULO_REVISION,
  type ItemRevision,
  type RevisionLote,
} from '@/lib/tramites/carga-documentos/revision';
import { liberarUrlsVer } from '@/lib/tramites/carga-documentos/urls-ver';
import { CLAVE_SIN_TRAMITE, GrupoRevision } from './revision-carga/GrupoRevision';
import { AvisoReemplazoMasivo } from './revision-carga/ConflictosCarga';

/**
 * Épica #14676 · HU 5.5 — ventana «Revisa antes de cargar». Modal normal (no lateral) con un bloque por trámite, la
 * carpeta sin trámite, el resumen arriba y el pie con «Cancelar carga» y «Cargar N documentos».
 *
 * Cada decisión guarda con PATCH (ver `useRevisionLote`: optimista, agrupada y con reversión). Cerrar con la X o con
 * Escape NO descarta: la revisión sigue en el servidor y se reabre desde la tarjeta. El resultado de la carga es de la
 * HU 5.7: al confirmar con éxito se avisa a quien la monta (`onConfirmado`).
 *
 * Lotes grandes: los grupos son plegables (con muchos trámites arrancan plegados salvo los primeros), las filas están
 * memoizadas y cada decisión cambia solo las referencias de los archivos tocados.
 */

const MAX_GRUPOS_ABIERTOS_AL_INICIO = 8;
const GRUPOS_ABIERTOS_SI_SON_MUCHOS = 3;

export interface RevisionCargaModalProps {
  loteId: string;
  tenantId?: string;
  /** «Volver» (X / Escape): cierra la ventana sin perder la revisión. */
  onVolver: () => void;
  /** El servidor aceptó confirmar (la HU 5.7 muestra el resultado). */
  onConfirmado: () => void;
  /** Cancela el lote en el servidor; `true` si quedó cancelado. */
  onCancelar: () => Promise<boolean>;
  cancelando: boolean;
  errorCancelar: string | null;
}

export function RevisionCargaModal({ loteId, tenantId, onVolver, onConfirmado, onCancelar, cancelando, errorCancelar }: RevisionCargaModalProps) {
  const r = useRevisionLote({ loteId, tenantId });
  const { estado, datos, items, resumen, marcar, elegirTipo, elegirTramite, decidir } = r;
  const [confirmandoCancelar, setConfirmandoCancelar] = useState(false);
  const [abiertos, setAbiertos] = useState<ReadonlySet<string>>(new Set());
  const regionLista = useRegionVivaLista();
  // Al cerrar la ventana se sueltan las URLs de los archivos abiertos con «Ver».
  useEffect(() => liberarUrlsVer, []);

  // Grupos: un pase por los archivos en su orden de llegada; el trámite actual de cada uno manda.
  const { grupos, sinAsignar } = useMemo(() => {
    const porTramite = new Map<string, ItemRevision[]>();
    const sin: ItemRevision[] = [];
    datos?.tramites.forEach((t) => porTramite.set(t.instanceId, []));
    for (const id of datos?.orden ?? []) {
      const it = items[id];
      if (!it) continue;
      const lista = it.instanceId ? porTramite.get(it.instanceId) : undefined;
      (lista ?? sin).push(it);
    }
    return {
      grupos: (datos?.tramites ?? []).map((t) => ({ tramite: t, archivos: porTramite.get(t.instanceId) ?? [] })),
      sinAsignar: sin,
    };
  }, [datos, items]);

  // Plegado inicial (una vez por revisión cargada): pocos grupos = todos abiertos; muchos = solo los primeros.
  const inicializadoPara = useRef<RevisionLote | null>(null);
  useEffect(() => {
    if (!datos || inicializadoPara.current === datos) return;
    inicializadoPara.current = datos;
    const conArchivos = datos.tramites.filter((t) => t.archivoIds.length > 0);
    const base = conArchivos.length <= MAX_GRUPOS_ABIERTOS_AL_INICIO ? conArchivos : conArchivos.slice(0, GRUPOS_ABIERTOS_SI_SON_MUCHOS);
    setAbiertos(new Set([CLAVE_SIN_TRAMITE, ...base.map((t) => t.instanceId)]));
  }, [datos]);

  const alternar = useCallback((clave: string) => {
    setAbiertos((prev) => {
      const sig = new Set(prev);
      if (!sig.delete(clave)) sig.add(clave);
      return sig;
    });
  }, []);
  const abrirTodo = () => setAbiertos(new Set([CLAVE_SIN_TRAMITE, ...grupos.map((g) => g.tramite.instanceId)]));
  const plegarTodo = () => setAbiertos(new Set([CLAVE_SIN_TRAMITE]));

  const decidirVarios = useCallback(
    (ids: readonly string[], cambio: { incluir?: boolean; reemplazar?: boolean }) => ids.forEach((id) => decidir(id, cambio)),
    [decidir],
  );

  const ocupado = r.confirmando || cancelando;
  const sinMarcar = resumen.marcados === 0;
  const hayArchivos = resumen.archivosTotal > 0;
  const hayVarios = grupos.filter((g) => g.archivos.length > 0).length > 3;
  const hayTramitesParaAsignar = (datos?.tramites.length ?? 0) > 0;
  const nSinAsignar = useMemo(() => Object.values(items).filter(estaSinAsignar).length, [items]);

  const confirmar = async () => {
    if (await r.confirmar()) onConfirmado();
  };
  const cancelarCarga = async () => {
    if (await onCancelar()) setConfirmandoCancelar(false);
  };

  const estadoGuardado =
    r.guardado === 'guardando' ? TEXTO_GUARDANDO : r.guardado === 'guardado' ? TEXTO_GUARDADO : '';

  return (
    <>
      <Modal
        open
        size="xl"
        icono="archivo"
        title={TITULO_REVISION}
        description={AYUDA_REVISION}
        busy={ocupado}
        closeOnBackdrop={false}
        onClose={onVolver}
        bodyClassName="flex flex-col gap-3"
        footer={
          estado === 'listo' ? (
            <div className="space-y-2">
              {resumen.reemplazos > 0 ? (
                <InlineAlert tone="warning" compact vivo={false}>
                  {textoReemplazos(resumen.reemplazos)}
                </InlineAlert>
              ) : null}
              <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2">
                <div className="min-w-0 text-sm text-[color:var(--di-text-primary)]">
                  <p className="m-0 font-semibold" data-testid="revision-contador">
                    {textoMarcados(resumen.marcados, resumen.archivosTotal, resumen.tramitesConMarcados)}
                  </p>
                  <p
                    role="status"
                    aria-live="polite"
                    aria-atomic="true"
                    data-testid="revision-guardado"
                    className="m-0 min-h-4 text-xs text-[color:var(--di-text-tertiary)]"
                  >
                    {regionLista ? estadoGuardado : ''}
                  </p>
                </div>
                <div className="flex flex-wrap justify-end gap-2">
                  <Button className="min-h-11!" variant="ghost" disabled={ocupado} onClick={() => setConfirmandoCancelar(true)}>
                    Cancelar carga
                  </Button>
                  <Button className="min-h-11!"
                    disabled={sinMarcar || ocupado}
                    onClick={() => void confirmar()}
                  >
                    {r.confirmando ? 'Cargando…' : textoBotonCargar(resumen.marcados, resumen.reemplazos)}
                  </Button>
                </div>
              </div>
            </div>
          ) : undefined
        }
      >
        {estado === 'cargando' ? <VehicleLoader label={TEXTO_ABRIENDO} /> : null}

        {estado === 'error' ? (
          <InlineAlert
            tone="error"
            action={
              <Button className="max-lg:min-h-11!" size="sm" onClick={r.recargar}>
                Reintentar
              </Button>
            }
          >
            {r.errorCarga}
          </InlineAlert>
        ) : null}

        {estado === 'listo' && datos ? (
          <>
            {!datos.ocrHabilitado ? (
              <InlineAlert tone="info" vivo={false}>
                {TEXTO_OCR_APAGADO}
              </InlineAlert>
            ) : null}
            {r.errorGuardado ? <InlineAlert tone="error">{r.errorGuardado}</InlineAlert> : null}
            {r.errorConfirmar ? <InlineAlert tone="error">{r.errorConfirmar}</InlineAlert> : null}
            {errorCancelar ? <InlineAlert tone="error">{errorCancelar}</InlineAlert> : null}
            {nSinAsignar > 0 ? (
              <InlineAlert tone="info" vivo={false}>
                {nSinAsignar === 1
                  ? '1 documento espera que elijas su tipo o su trámite.'
                  : `${nSinAsignar} documentos esperan que elijas su tipo o su trámite.`}
              </InlineAlert>
            ) : null}
            <AvisoReemplazoMasivo items={items} deshabilitado={ocupado} decidirVarios={decidirVarios} />

            <Resumen resumen={resumen} />

            {!hayArchivos ? (
              <p className="py-6 text-center text-sm text-[color:var(--di-text-tertiary)]">{TEXTO_SIN_ARCHIVOS}</p>
            ) : (
              <>
                {hayVarios ? (
                  <div className="flex justify-end gap-2">
                    <Button className="max-lg:min-h-11!" variant="ghost" size="sm" onClick={abrirTodo}>
                      Abrir todos
                    </Button>
                    <Button className="max-lg:min-h-11!" variant="ghost" size="sm" onClick={plegarTodo}>
                      Plegar todos
                    </Button>
                  </div>
                ) : null}
                <div className="space-y-3">
                  {sinAsignar.length > 0 ? (
                    <GrupoRevision
                      loteId={loteId}
                      tenantId={tenantId}
                      tramite={null}
                      archivos={sinAsignar}
                      tramites={hayTramitesParaAsignar ? datos.tramites : []}
                      ocrHabilitado={datos.ocrHabilitado}
                      abierto={abiertos.has(CLAVE_SIN_TRAMITE)}
                      deshabilitado={ocupado}
                      onAlternar={alternar}
                      onMarcar={marcar}
                      onTipo={elegirTipo}
                      onTramite={elegirTramite}
                    />
                  ) : null}
                  {grupos.map((g) => (
                    <GrupoRevision
                      key={g.tramite.instanceId}
                      loteId={loteId}
                      tenantId={tenantId}
                      tramite={g.tramite}
                      archivos={g.archivos}
                      tramites={datos.tramites}
                      ocrHabilitado={datos.ocrHabilitado}
                      abierto={abiertos.has(g.tramite.instanceId)}
                      deshabilitado={ocupado}
                      onAlternar={alternar}
                      onMarcar={marcar}
                      onTipo={elegirTipo}
                      onTramite={elegirTramite}
                    />
                  ))}
                </div>
              </>
            )}
          </>
        ) : null}
      </Modal>

      {confirmandoCancelar ? (
        <Modal
          open
          size="sm"
          icono="alerta"
          title={TEXTO_CANCELAR_TITULO}
          description={TEXTO_CANCELAR_CUERPO}
          busy={cancelando}
          onClose={() => setConfirmandoCancelar(false)}
          footer={
            <div className="flex flex-wrap justify-end gap-2">
              <Button className="min-h-11!" variant="ghost" data-autofocus disabled={cancelando} onClick={() => setConfirmandoCancelar(false)}>
                Seguir revisando
              </Button>
              <Button className="min-h-11!" variant="alerta" disabled={cancelando} onClick={() => void cancelarCarga()}>
                {cancelando ? 'Cancelando…' : 'Cancelar carga'}
              </Button>
            </div>
          }
        >
          {errorCancelar ? <InlineAlert tone="error">{errorCancelar}</InlineAlert> : <span className="sr-only">Esta acción no se puede deshacer.</span>}
        </Modal>
      ) : null}
    </>
  );
}

function Resumen({ resumen }: { resumen: ReturnType<typeof useRevisionLote>['resumen'] }) {
  const celdas: [string, number, boolean, boolean][] = [
    ['Archivos', resumen.archivosTotal, true, false],
    ['Para cargar', resumen.marcados, true, false],
    ['Por revisar', resumen.desmarcados, true, false],
    ['Ya cargados', resumen.yaCargados, resumen.yaCargados > 0, false],
    ['Sin asignar', resumen.sinAsignar, resumen.sinAsignar > 0, true],
    ['Con error', resumen.conError, resumen.conError > 0, true],
    ['Reemplazos', resumen.reemplazos, resumen.reemplazos > 0, true],
  ];
  return (
    <dl data-testid="revision-resumen" className="m-0 flex flex-wrap gap-2">
      {celdas
        .filter(([, , ver]) => ver)
        .map(([etiqueta, valor, , aviso]) => (
          <div
            key={etiqueta}
            className="min-w-[6.5rem] flex-1 rounded-[9px] border border-[color:var(--di-border)] px-3 py-1.5 sm:flex-none"
          >
            <dt className="text-xs text-[color:var(--di-text-tertiary)]">{etiqueta}</dt>
            <dd
              className={`m-0 text-lg font-bold tabular-nums ${aviso ? 'text-[color:var(--badge-warning-fg)]' : 'text-[color:var(--di-heading)]'}`}
            >{valor.toLocaleString('es-CO')}</dd>
          </div>
        ))}
    </dl>
  );
}
