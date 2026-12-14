'use client';

import { useEffect, useRef, useState } from 'react';
import { Icono } from '@flit/ui/Icono';
import { Placa } from '@flit/ui/Placa';
import { Modal } from '@/components/atom/Modal';
import { InlineAlert } from '@/components/atom/InlineAlert';
import {
  TABLA_HEADER_BG,
  TABLA_HEADER_CELL_CLS,
  TABLA_HEADER_FG,
  TABLA_MOVIL_ROW_CLS,
  TABLA_MOVIL_TABLE_CLS,
  TABLA_MOVIL_TBODY_CLS,
  TABLA_MOVIL_THEAD_CLS,
  TABLA_ROW_HOVER_CLS,
  TABLA_TARJETA_CLS,
} from '@/components/atom/table-styles';
import { obtenerFuenteCargaDocumentos, obtenerFuenteLicenciasOt } from '@/lib/tramites/carga-documentos/fuente';
import { enviarLotePorTramite, ErrorEnvioLote } from '@/lib/tramites/carga-documentos/enviar';
import { TEXTO_CANCELAR_FALLA, TEXTO_NO_CANCELABLE, TIPO_LOTE_LICENCIAS, type TipoLote } from '@/lib/tramites/carga-documentos/lote';
import { ErrorCargaDocumentos } from '@/lib/tramites/carga-documentos/zip';
import {
  clasificarLicencias,
  TEXTO_ANADE_UNA,
  TEXTO_ANALIZAR_LICENCIAS,
  TEXTO_AYUDA_LICENCIAS,
  TEXTO_ENVIANDO_LICENCIAS,
  TEXTO_LICENCIAS_DEMASIADAS,
  TEXTO_LICENCIAS_GENERAL,
  TEXTO_LICENCIAS_QUIPUX,
  TEXTO_LICENCIAS_SIN_ELEGIBLES,
  TEXTO_LICENCIAS_SIN_ELEGIBLES_CARGA,
  TEXTO_LICENCIAS_TRAMITES_TITULO,
  textoExcedidosLicencias,
  textoNoElegiblesLicencias,
  tituloVentanaLicencias,
  type TramiteLicencia,
} from '@/lib/tramites/carga-documentos/licencias';
import { ChipEstadoTramite } from './carga-documentos/ChipEstadoTramite';
import { AvisoLoteActivo } from './carga-documentos/AvisoLoteActivo';
import { VistaAnalizando } from './carga-documentos/VistaAnalizando';
import { ZonaSueltaLicencias } from './carga-documentos/ZonaSueltaLicencias';

/**
 * Épica #14676 · HU #15067 — ventana «Cargar licencias · N trámites» de la bandeja del OT.
 *
 * Modal normal (no lateral) con UNA zona general de soltado (sin zona por trámite ni zip), la lista de los trámites contra los
 * que se compara y «Analizar licencias». El OT no elige nada por archivo: la asignación al trámite es automática (por el ID,
 * la placa o el VIN del nombre, o por lo que lee el OCR) y las dudas se resuelven después, en «Revisa antes de cargar».
 * «Analizar licencias» crea el lote, sube los PDF, lo inicia y entrega el lote a la tarjeta flotante.
 */

export interface CargaLicenciasModalProps {
  open: boolean;
  onClose: () => void;
  /** Los que entran (Entregados o Aprobados, recortados al tope). */
  tramites: readonly TramiteLicencia[];
  noElegibles: number;
  excedidos: number;
  /** Super Admin: organismo de tránsito de la carga (`?transitOfficeId=`). */
  organismoId?: string;
  /** El lote quedó en cola: quien monta la ventana la cierra y muestra la tarjeta flotante. */
  onLoteIniciado: (loteId: string, organismoId?: string, tipo?: TipoLote) => void;
  /** 409 `lote_activo` → «Retomar»: abre la tarjeta del lote que ya existe. */
  onRetomarLote: (loteId: string, organismoId?: string, tipo?: TipoLote) => void;
}

type EstadoEnvio =
  | { estado: 'reposo' }
  | { estado: 'enviando'; hechos: number; total: number }
  | { estado: 'error'; mensaje: string; loteActivoId?: string; reintentable: boolean };

const nuevaClave = () =>
  typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function'
    ? crypto.randomUUID()
    : `lote-${Date.now()}-${Math.random().toString(36).slice(2)}`;

const BOTON_SECUNDARIO =
  'rounded-lg border border-[var(--border-strong)] px-4 py-2 text-sm font-semibold text-foreground transition hover:bg-secondary focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand max-lg:min-h-11!';
const CELDA =
  'border-y px-3.5 py-2 align-middle max-lg:block max-lg:rounded-none! max-lg:border-0! max-lg:bg-transparent! max-lg:px-0 max-lg:py-1 max-lg:text-left';
const BORDE_FILA = { borderColor: 'var(--di-border)' } as const;
const COLUMNAS = ['ID', 'Placa', 'VIN', 'Estado'] as const;
/** Filas de la lista de trámites que se pintan de una vez; el resto, con «Mostrar más». */
const FILAS_POR_TANDA = 25;

/** Errores que reintentar no arregla: se explican y no se ofrece «Reintentar». */
const NO_REINTENTABLES: ReadonlySet<string> = new Set([
  'QUIPUX_READONLY',
  'sin_tramites_elegibles',
  'seleccion_vacia',
  'excede_tope_archivos',
  'excede_tope_total',
]);

/** Texto de un error de envío: el del servidor por código y, si no, el que ya trae el error. */
function textoErrorEnvio(e: ErrorEnvioLote): string {
  switch (e.codigo) {
    case 'excede_tope_archivos':
    case 'excede_tope_total':
      return TEXTO_LICENCIAS_DEMASIADAS;
    case 'sin_tramites_elegibles':
      return TEXTO_LICENCIAS_SIN_ELEGIBLES_CARGA;
    case 'QUIPUX_READONLY':
      return TEXTO_LICENCIAS_QUIPUX;
    case 'seleccion_vacia':
      return TEXTO_LICENCIAS_SIN_ELEGIBLES;
    default:
      return e.message || TEXTO_LICENCIAS_GENERAL;
  }
}

function TablaTramites({ tramites }: { tramites: readonly TramiteLicencia[] }) {
  const [visibles, setVisibles] = useState(FILAS_POR_TANDA);
  const filas = tramites.slice(0, visibles);
  const restantes = tramites.length - filas.length;
  return (
    <section aria-label={TEXTO_LICENCIAS_TRAMITES_TITULO} className="flex flex-col gap-2" data-testid="tramites-licencias">
      <h3 className="m-0 text-sm font-bold text-[color:var(--di-heading)]">{TEXTO_LICENCIAS_TRAMITES_TITULO}</h3>
      <div className={TABLA_TARJETA_CLS}>
        <table className={`w-full border-separate border-spacing-y-0 text-left text-xs ${TABLA_MOVIL_TABLE_CLS}`}>
          <caption className="sr-only">Trámites contra los que se comparan las licencias</caption>
          <thead className={TABLA_MOVIL_THEAD_CLS}>
            <tr>
              {COLUMNAS.map((c) => (
                <th key={c} scope="col" className={TABLA_HEADER_CELL_CLS} style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}>
                  {c}
                </th>
              ))}
            </tr>
          </thead>
          <tbody className={TABLA_MOVIL_TBODY_CLS}>
            {filas.map((t) => (
              <tr key={t.id} className={`${TABLA_ROW_HOVER_CLS} ${TABLA_MOVIL_ROW_CLS} max-lg:hover:bg-[var(--table-row-hover)]`}>
                <td className={CELDA} style={BORDE_FILA}>
                  <span className="text-sm font-bold text-foreground">{t.referenceNumber}</span>
                </td>
                <td className={CELDA} style={BORDE_FILA}>
                  {t.placa ? <Placa placa={t.placa} /> : <span className="text-muted-foreground">Sin placa</span>}
                </td>
                <td className={`${CELDA} [overflow-wrap:anywhere]`} style={BORDE_FILA}>
                  {t.vin ?? <span className="text-muted-foreground">Sin VIN</span>}
                </td>
                <td className={CELDA} style={BORDE_FILA}>
                  <ChipEstadoTramite estado={t.estado} />
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {restantes > 0 ? (
        <button type="button" onClick={() => setVisibles((v) => v + FILAS_POR_TANDA)} className={`self-start ${BOTON_SECUNDARIO} text-xs`}>
          Mostrar más trámites ({restantes} restantes)
        </button>
      ) : null}
    </section>
  );
}

export function CargaLicenciasModal({ open, onClose, tramites, noElegibles, excedidos, organismoId, onLoteIniciado, onRetomarLote }: CargaLicenciasModalProps) {
  const [archivos, setArchivos] = useState<File[]>([]);
  const [errores, setErrores] = useState<string[]>([]);
  const [anuncio, setAnuncio] = useState('');
  const [confirmandoSalida, setConfirmandoSalida] = useState(false);
  const [envio, setEnvio] = useState<EstadoEnvio>({ estado: 'reposo' });
  const [cancelandoActivo, setCancelandoActivo] = useState(false);
  const [errorActivo, setErrorActivo] = useState<string | null>(null);
  const abortoEnvio = useRef<AbortController | null>(null);
  const n = tramites.length;
  const enviando = envio.estado === 'enviando';
  const loteActivoId = envio.estado === 'error' ? envio.loteActivoId : undefined;
  const sinTramites = n === 0;

  // Si la ventana se desmonta a mitad del envío, se corta y el lote a medias se cancela.
  useEffect(() => () => abortoEnvio.current?.abort(), []);

  const agregar = (nuevos: File[]) => {
    const { aceptados, errores: rechazos } = clasificarLicencias(nuevos, archivos);
    if (aceptados.length > 0) {
      setArchivos((prev) => [...prev, ...aceptados]);
      setAnuncio(`${aceptados.length} ${aceptados.length === 1 ? 'archivo añadido' : 'archivos añadidos'}.`);
    } else setAnuncio('');
    setErrores(rechazos);
  };
  const quitar = (i: number) => {
    setAnuncio(`Se quitó ${archivos[i]?.name ?? 'el archivo'}.`);
    setArchivos((prev) => prev.filter((_, k) => k !== i));
    setErrores([]);
  };

  const analizar = async () => {
    if (enviando || archivos.length === 0 || sinTramites) return;
    const ctl = new AbortController();
    abortoEnvio.current = ctl;
    setErrorActivo(null);
    setEnvio({ estado: 'enviando', hechos: 0, total: archivos.length });
    try {
      const fuente = obtenerFuenteLicenciasOt();
      const loteId = await enviarLotePorTramite({
        // En licencias no hay trámite por archivo: crear el lote y subir un PDF sueltos usan los métodos propios de la fuente.
        fuente: {
          ...fuente,
          crearLotePorTramite: async (ids, clave, org) => ({ id: (await fuente.crearLote(ids, clave, org)).id, maxZipMb: null }),
          subirArchivoTramite: (idLote, _instanceId, file, signal, org) => fuente.subirArchivo(idLote, file, signal, org),
        },
        instanceIds: tramites.map((t) => t.id),
        // Las licencias no se atan a un trámite al subir: una sola «bolsa» de archivos.
        archivos: { general: archivos },
        tenantId: organismoId,
        claveIdempotencia: nuevaClave(),
        signal: ctl.signal,
        onProgreso: (hechos, total) => {
          if (!ctl.signal.aborted) setEnvio({ estado: 'enviando', hechos, total });
        },
      });
      if (ctl.signal.aborted) return;
      onLoteIniciado(loteId, organismoId, TIPO_LOTE_LICENCIAS);
      onClose();
    } catch (e) {
      if (ctl.signal.aborted) return;
      if (e instanceof ErrorEnvioLote) {
        setEnvio({ estado: 'error', mensaje: textoErrorEnvio(e), loteActivoId: e.loteActivoId, reintentable: !(e.codigo && NO_REINTENTABLES.has(e.codigo)) });
      } else setEnvio({ estado: 'error', mensaje: TEXTO_LICENCIAS_GENERAL, reintentable: true });
    }
  };

  /** 409 `lote_activo` → «Retomar»: si el lote activo es de licencias se sigue por su fuente; si no, por la de documentos. */
  const retomar = async () => {
    if (!loteActivoId) return;
    let tipo: TipoLote | undefined;
    try {
      await obtenerFuenteLicenciasOt().obtenerLote(loteActivoId, undefined, organismoId);
      tipo = TIPO_LOTE_LICENCIAS;
    } catch {
      tipo = undefined;
    }
    onRetomarLote(loteActivoId, tipo ? organismoId : undefined, tipo);
    onClose();
  };

  /** «Cancelar y empezar de nuevo»: cancela el lote activo, sea de licencias o de documentos. */
  const cancelarYEmpezar = async () => {
    if (!loteActivoId) return;
    setCancelandoActivo(true);
    setErrorActivo(null);
    try {
      try {
        await obtenerFuenteLicenciasOt().cancelarLote(loteActivoId, organismoId);
      } catch (e) {
        if (e instanceof ErrorCargaDocumentos && e.status === 404) await obtenerFuenteCargaDocumentos().cancelarLote(loteActivoId);
        else throw e;
      }
      setEnvio({ estado: 'reposo' });
    } catch (e) {
      const err = e instanceof ErrorCargaDocumentos ? e : null;
      if (err?.status === 404) setEnvio({ estado: 'reposo' });
      else setErrorActivo(err?.codigo === 'lote_no_cancelable' ? TEXTO_NO_CANCELABLE : TEXTO_CANCELAR_FALLA);
    } finally {
      setCancelandoActivo(false);
    }
  };

  const pedirCierre = () => {
    if (archivos.length > 0) setConfirmandoSalida(true);
    else onClose();
  };

  const idAyudaAnalizar = 'ayuda-analizar-licencias';
  const puedeAnalizar = archivos.length > 0 && !sinTramites && !enviando;

  return (
    <Modal
      open={open}
      onClose={pedirCierre}
      busy={enviando}
      title={tituloVentanaLicencias(n)}
      icono="nube-subir"
      size="xl"
      description={TEXTO_AYUDA_LICENCIAS}
      footer={
        <div className="flex flex-col gap-2">
          {enviando ? (
            <p className="m-0 text-xs text-muted-foreground" aria-live="polite">
              {TEXTO_ENVIANDO_LICENCIAS}
            </p>
          ) : confirmandoSalida ? (
            <div role="alertdialog" aria-label="Confirmar salida" className="flex flex-wrap items-center justify-between gap-3">
              <p className="m-0 text-sm font-semibold text-foreground">Si sales, se descartan los archivos que añadiste. ¿Salir?</p>
              <div className="flex gap-2">
                <button type="button" onClick={() => setConfirmandoSalida(false)} className={BOTON_SECUNDARIO}>
                  Seguir aquí
                </button>
                <button
                  type="button"
                  onClick={onClose}
                  className="rounded-lg bg-flit-brand px-4 py-2 text-sm font-semibold text-white transition hover:opacity-90 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand max-lg:min-h-11!"
                >
                  Salir
                </button>
              </div>
            </div>
          ) : (
            <div className="flex flex-wrap items-center justify-between gap-3">
              <p id={idAyudaAnalizar} className="m-0 text-xs text-muted-foreground" aria-live="polite">
                {archivos.length === 0
                  ? TEXTO_ANADE_UNA
                  : `${archivos.length} ${archivos.length === 1 ? 'licencia lista' : 'licencias listas'} para analizar.`}
              </p>
              <div className="flex gap-2">
                <button type="button" onClick={pedirCierre} className={BOTON_SECUNDARIO}>
                  Cancelar
                </button>
                <button
                  type="button"
                  disabled={!puedeAnalizar}
                  aria-describedby={idAyudaAnalizar}
                  onClick={() => void analizar()}
                  className="inline-flex items-center gap-1.5 rounded-lg bg-flit-brand px-4 py-2 text-sm font-semibold text-white transition hover:opacity-90 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand disabled:cursor-not-allowed disabled:opacity-50 max-lg:min-h-11!"
                >
                  <Icono nombre="nube-subir" className="h-4 w-4" />
                  {TEXTO_ANALIZAR_LICENCIAS}
                </button>
              </div>
            </div>
          )}
        </div>
      }
    >
      <p role="status" aria-live="polite" aria-atomic="true" className="sr-only" data-testid="anuncio-licencias">
        {anuncio}
      </p>
      {enviando ? (
        <VistaAnalizando hechos={envio.hechos} total={envio.total} tipo={TIPO_LOTE_LICENCIAS} />
      ) : (
        <div className="flex flex-col gap-4 pb-2">
          {loteActivoId ? (
            <AvisoLoteActivo
              ocupado={cancelandoActivo}
              error={errorActivo}
              onRetomar={() => void retomar()}
              onCancelarYEmpezar={() => void cancelarYEmpezar()}
            />
          ) : envio.estado === 'error' ? (
            <InlineAlert
              tone="error"
              action={
                envio.reintentable ? (
                  <button type="button" onClick={() => void analizar()} className={`${BOTON_SECUNDARIO} text-xs`}>
                    Reintentar
                  </button>
                ) : undefined
              }
            >
              {envio.mensaje}
            </InlineAlert>
          ) : null}
          {noElegibles > 0 ? (
            <InlineAlert tone="warning" compact>
              {textoNoElegiblesLicencias(noElegibles)}
            </InlineAlert>
          ) : null}
          {excedidos > 0 ? (
            <InlineAlert tone="warning" compact>
              {textoExcedidosLicencias()}
            </InlineAlert>
          ) : null}
          {sinTramites ? <InlineAlert tone="warning">{TEXTO_LICENCIAS_SIN_ELEGIBLES}</InlineAlert> : null}
          <ZonaSueltaLicencias archivos={archivos} errores={errores} deshabilitada={sinTramites} onAgregar={agregar} onQuitar={quitar} />
          {n > 0 ? <TablaTramites tramites={tramites} /> : null}
        </div>
      )}
    </Modal>
  );
}
