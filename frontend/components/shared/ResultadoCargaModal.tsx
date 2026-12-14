'use client';

import { useEffect, useRef } from 'react';
import { Modal } from '@/components/atom/Modal';
import { Button } from '@flit/ui/Button';
import { InlineAlert } from '@flit/ui/InlineAlert';
import { Cargador, VehicleLoader } from '@flit/ui/Loader';
import { BarraProgreso } from '@flit/ui/BarraProgreso';
import { useResultadoLote } from '@/hooks/useResultadoLote';
import { TIPO_LOTE_LICENCIAS, type LoteCarga } from '@/lib/tramites/carga-documentos/lote';
import {
  ETIQUETA_AVANCE_LICENCIAS,
  marcadasLicencias,
  TEXTO_CARGANDO_LICENCIAS,
  TITULO_CARGANDO_LICENCIAS,
  textoAvanceLicencias,
  textoLicenciasAdjuntadas,
} from '@/lib/tramites/carga-documentos/licencias';
import { ResultadoLicencias } from './resultado-carga/ResultadoLicencias';
import {
  anuncioResultado,
  AYUDA_RESULTADO,
  cuantosReintentables,
  archivosNoCargados,
  TEXTO_ABRIENDO_RESULTADO,
  TEXTO_CARGANDO_RESULTADO,
  TEXTO_FALLO_TOTAL,
  TEXTO_RESULTADO_CANCELADO,
  TEXTO_RESULTADO_EXPIRADO,
  TEXTO_SIGUE_EN_SEGUNDO_PLANO,
  TEXTO_SIN_DOCUMENTOS,
  textoAvanceConfirmacion,
  textoCifraCargados,
  textoCifraNoCargados,
  textoCifraTramites,
  textoReemplazados,
  textoReintentar,
  textoTodoCargado,
  textoTramitesCompletos,
  TITULO_CARGANDO,
  TITULO_RESULTADO,
  type ResultadoLote,
} from '@/lib/tramites/carga-documentos/resultado';
import { usePermissions } from '@/hooks/usePermissions';
import { TablaFaltantes, TablaNoCargados } from './resultado-carga/TablasResultado';

/**
 * Épica #14676 · HU 5.7 — ventana «Carga terminada». Modal normal (no lateral), la misma de la revisión: mientras el lote
 * se adjunta muestra el avance (`VehicleLoader` + «{x} de {y} documentos», sin botones salvo «Cerrar», que deja seguir en
 * segundo plano) y, al terminar, el resultado: tres cifras, la tabla «No se cargaron» (solo si hay), la de lo que sigue
 * faltando por trámite y las acciones «Nueva carga» / «Volver al listado» (+ «Reintentar» los fallos técnicos).
 *
 * Accesibilidad: al abrir, el foco va al título (lo hace el `Modal`); al llegar el resultado vuelve al título y una región
 * viva dice las cifras; el avance se anuncia cada 10 %, no por documento.
 */

export interface ResultadoCargaModalProps {
  /** El lote tal como lo sigue el Shell (estado y avance vivos). */
  lote: LoteCarga;
  tenantId?: string;
  /** «Cerrar»: deja la tarjeta con «Ver resultado»; la carga sigue en segundo plano. */
  onCerrar: () => void;
  /** Vuelve al paso de carga con los mismos trámites. */
  onNuevaCarga: () => void;
  /** Cierra, limpia la selección y refresca el listado. */
  onVolverAlListado: (resultado: ResultadoLote | null) => void;
  /** El servidor aceptó el reintento: el seguimiento vuelve a consultar el lote. */
  onReintentado: () => void;
}

export function ResultadoCargaModal({ lote, tenantId, onCerrar, onNuevaCarga, onVolverAlListado, onReintentado }: ResultadoCargaModalProps) {
  const lic = lote.tipo === TIPO_LOTE_LICENCIAS;
  const r = useResultadoLote({ loteId: lote.id, tenantId, estadoLote: lote.estado, tipo: lote.tipo });
  // El OT no tiene acceso a `/tramites/{id}` (lo redirige a su bandeja): no se le ofrecen enlaces allí.
  const { isOtAdmin: sinEnlaces } = usePermissions();
  const cuerpoRef = useRef<HTMLDivElement>(null);
  const { estado, datos } = r;

  // Al llegar el resultado el foco vuelve al título «Carga terminada» (el cuerpo cambió bajo el foco).
  useEffect(() => {
    if (estado !== 'listo') return;
    const titulo = cuerpoRef.current?.closest('[role="dialog"]')?.querySelector<HTMLElement>('h2');
    titulo?.focus();
  }, [estado]);

  const cerrado = lote.estado === 'completado' || lote.estado === 'completado_parcial';
  const adjuntando = !cerrado && (lote.estado === 'confirmando' || lote.estado === 'listo_revision');
  const fallo = lote.estado === 'fallido';
  const vencido = lote.estado === 'expirado' || lote.estado === 'cancelado';

  const avance = lote.avance;
  const hechosServidor = (avance.archivosAdjuntados ?? 0) + (avance.archivosNoCargados ?? 0);
  // Licencias: el avance cuenta solo las que se marcaron (los PDF desmarcados no se cargan).
  const marcadas = lic ? marcadasLicencias(lote.id) : null;
  const total = marcadas ?? hechosServidor + (avance.archivosPorConfirmar ?? 0);
  const hechos = marcadas ? Math.min(hechosServidor, marcadas) : hechosServidor;
  const hayAvance = avance.archivosPorConfirmar !== undefined && total > 0;
  const pct = hayAvance ? Math.floor((hechos / total) * 100) : 0;
  const textoCargando = lic ? TEXTO_CARGANDO_LICENCIAS : TEXTO_CARGANDO_RESULTADO;
  const avanceTexto = (x: number, y: number) => (lic ? textoAvanceLicencias(x, y) : textoAvanceConfirmacion(x, y));
  const anuncioAvance = hayAvance ? `${lic ? 'Cargando licencias' : 'Cargando documentos'}: ${Math.floor(pct / 10) * 10} %.` : textoCargando;

  const titulo = cerrado || fallo || vencido ? TITULO_RESULTADO : lic ? TITULO_CARGANDO_LICENCIAS : TITULO_CARGANDO;
  const noCargados = datos ? archivosNoCargados(datos) : [];
  const reintentables = datos ? cuantosReintentables(datos) : 0;
  const todoCargado = !!datos && datos.resumen.noCargados === 0 && datos.resumen.cargados > 0;
  const sinDocumentos = !!datos && datos.resumen.cargados === 0 && datos.resumen.noCargados === 0;

  const reintentar = async () => {
    if (await r.reintentarPendientes()) onReintentado();
  };

  const conResultado = estado === 'listo' && datos;

  return (
    <Modal
      open
      size="xl"
      icono="archivo"
      title={titulo}
      description={conResultado && !lic ? AYUDA_RESULTADO : undefined}
      busy={r.reintentando}
      closeOnBackdrop={false}
      onClose={onCerrar}
      bodyClassName="space-y-3"
      footer={
        conResultado ? (
          <div className="flex flex-wrap justify-end gap-2">
            {/* Mismo estilo que «Volver» de la ventana de carga: la acción secundaria del flujo va en blanco con borde. */}
            <button
              type="button"
              disabled={r.reintentando}
              onClick={onNuevaCarga}
              className="min-h-11! rounded-lg border border-[var(--border-strong)] px-4 py-2 text-sm font-semibold text-foreground transition hover:bg-secondary focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand disabled:cursor-not-allowed disabled:opacity-50"
            >
              Nueva carga
            </button>
            <Button className="min-h-11!" disabled={r.reintentando} onClick={() => onVolverAlListado(datos)}>
              {lic ? 'Cerrar' : 'Volver al listado'}
            </Button>
          </div>
        ) : (
          <div className="flex flex-wrap justify-end gap-2">
            {vencido || fallo ? (
              <Button className="min-h-11!" disabled={r.reintentando} onClick={() => onVolverAlListado(null)}>
                Volver al listado
              </Button>
            ) : (
              <Button className="min-h-11!" variant="secondary" onClick={onCerrar}>
                Cerrar
              </Button>
            )}
          </div>
        )
      }
    >
      <div ref={cuerpoRef} className="flex flex-col gap-3" data-testid="resultado-carga">
        {/* Región viva siempre montada: avance cada 10 % y las cifras al terminar. */}
        <p role="status" aria-live="polite" aria-atomic="true" className="sr-only" data-testid="resultado-anuncio">
          {conResultado ? (lic ? textoLicenciasAdjuntadas(datos.resumen.cargados) : anuncioResultado(datos.resumen)) : adjuntando ? anuncioAvance : ''}
        </p>

        {adjuntando ? (
          <div className="flex flex-col items-center gap-2 py-4" data-testid="resultado-progreso">
            <span className="flit-cargador inline-flex" aria-hidden="true">
              <Cargador />
            </span>
            <p className="m-0 text-sm font-semibold text-[color:var(--di-heading)]">{textoCargando}</p>
            {hayAvance ? (
              <>
                <p className="m-0 text-sm tabular-nums text-[color:var(--di-text-tertiary)]">{avanceTexto(hechos, total)}</p>
                <BarraProgreso
                  className="max-w-sm"
                  etiqueta={lic ? ETIQUETA_AVANCE_LICENCIAS : 'Avance de la carga de documentos'}
                  valor={hechos}
                  maximo={total}
                  textoValor={avanceTexto(hechos, total)}
                />
              </>
            ) : null}
            <p className="m-0 text-xs text-[color:var(--di-text-tertiary)]">{TEXTO_SIGUE_EN_SEGUNDO_PLANO}</p>
          </div>
        ) : null}

        {fallo ? <InlineAlert tone="error">{TEXTO_FALLO_TOTAL}</InlineAlert> : null}
        {lote.estado === 'cancelado' ? <InlineAlert tone="info">{TEXTO_RESULTADO_CANCELADO}</InlineAlert> : null}
        {lote.estado === 'expirado' ? <InlineAlert tone="info">{TEXTO_RESULTADO_EXPIRADO}</InlineAlert> : null}

        {cerrado && estado === 'cargando' ? <VehicleLoader label={TEXTO_ABRIENDO_RESULTADO} /> : null}

        {cerrado && estado === 'expirado' ? <InlineAlert tone="info">{r.error}</InlineAlert> : null}

        {cerrado && (estado === 'error' || estado === 'no_disponible') ? (
          <InlineAlert
            tone={estado === 'error' ? 'error' : 'info'}
            action={
              <Button className="max-lg:min-h-11!" size="sm" onClick={r.recargar}>
                Reintentar
              </Button>
            }
          >
            {r.error}
          </InlineAlert>
        ) : null}

        {conResultado && lic ? (
          <>
            {noCargados.length > 0 && r.errorReintento ? <InlineAlert tone="error">{r.errorReintento}</InlineAlert> : null}
            {reintentables > 0 ? (
              <div className="flex justify-end">
                <Button className="max-lg:min-h-11!" variant="secondary" size="sm" disabled={r.reintentando} onClick={() => void reintentar()}>
                  {r.reintentando ? 'Reintentando…' : textoReintentar(reintentables)}
                </Button>
              </div>
            ) : null}
            <ResultadoLicencias datos={datos} />
          </>
        ) : null}

        {conResultado && !lic ? (
          <>
            <Cifras resumen={datos.resumen} />

            {sinDocumentos ? (
              <p className="py-4 text-center text-sm text-[color:var(--di-text-tertiary)]">{TEXTO_SIN_DOCUMENTOS}</p>
            ) : null}

            {todoCargado ? <InlineAlert tone="success" vivo={false}>{textoTodoCargado(datos.resumen.cargados)}</InlineAlert> : null}

            {noCargados.length > 0 ? (
              <>
                {r.errorReintento ? <InlineAlert tone="error">{r.errorReintento}</InlineAlert> : null}
                {reintentables > 0 ? (
                  <div className="flex justify-end">
                    <Button className="max-lg:min-h-11!" variant="secondary" size="sm" disabled={r.reintentando} onClick={() => void reintentar()}>
                      {r.reintentando ? 'Reintentando…' : textoReintentar(reintentables)}
                    </Button>
                  </div>
                ) : null}
                <TablaNoCargados archivos={noCargados} sinEnlaces={sinEnlaces} />
              </>
            ) : null}

            {datos.porTramite.length > 0 ? <TablaFaltantes tramites={datos.porTramite} sinEnlaces={sinEnlaces} /> : null}
          </>
        ) : null}
      </div>
    </Modal>
  );
}

function Cifras({ resumen }: { resumen: ResultadoLote['resumen'] }) {
  const celdas: { clave: string; etiqueta: string; valor: number; nota?: string; tono?: 'ok' | 'aviso' }[] = [
    {
      clave: 'cargados',
      etiqueta: textoCifraCargados(resumen.cargados),
      valor: resumen.cargados,
      nota: resumen.reemplazados > 0 ? textoReemplazados(resumen.reemplazados) : undefined,
      tono: 'ok',
    },
    { clave: 'no-cargados', etiqueta: textoCifraNoCargados(resumen.noCargados), valor: resumen.noCargados, tono: resumen.noCargados > 0 ? 'aviso' : undefined },
    {
      clave: 'tramites',
      etiqueta: textoCifraTramites(resumen.tramites),
      valor: resumen.tramites,
      nota: textoTramitesCompletos(resumen.tramitesCompletos, resumen.tramitesConFaltantes),
    },
  ];
  return (
    <dl data-testid="resultado-cifras" className="m-0 grid grid-cols-1 gap-2 sm:grid-cols-3">
      {celdas.map((c) => (
        <div key={c.clave} className="flex flex-col-reverse justify-end rounded-[9px] border border-[color:var(--di-border)] px-3 py-2">
          <dt className="text-sm text-[color:var(--di-text-primary)]">
            {c.etiqueta}
            {c.nota ? <span className="block text-xs text-[color:var(--di-text-tertiary)]">{c.nota}</span> : null}
          </dt>
          <dd
            className="m-0 text-2xl font-bold tabular-nums"
            style={{ color: c.tono === 'ok' ? 'var(--badge-success-fg)' : c.tono === 'aviso' ? 'var(--badge-warning-fg)' : 'var(--di-heading)' }}
          >
            {c.valor.toLocaleString('es-CO')}
          </dd>
        </div>
      ))}
    </dl>
  );
}
