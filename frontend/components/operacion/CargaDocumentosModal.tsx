'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { Icono } from '@flit/ui/Icono';
import { VehicleLoader } from '@flit/ui/Loader';
import { Modal } from '@/components/atom/Modal';
import { InlineAlert } from '@/components/atom/InlineAlert';
import { SectionTabs, type SectionTab } from '@/components/atom/SectionTabs';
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
import { Placa } from '@flit/ui/Placa';
import { obtenerFuenteCargaDocumentos } from '@/lib/tramites/carga-documentos/fuente';
import {
  textoExcedidos,
  textoNoElegibles,
  tituloVentana,
} from '@/lib/tramites/carga-documentos/seleccion';
import {
  clasificarArchivos,
  totalArchivos,
  type ArchivosPorTramite,
} from '@/lib/tramites/carga-documentos/archivos';
import {
  CONFIG_CARGA_DOCUMENTOS_POR_DEFECTO,
  type ConfigCargaDocumentos,
  type ItemFaltantes,
  type TramiteMarcado,
} from '@/lib/tramites/carga-documentos/tipos';
import { hrefTramite } from '@/lib/tramites/href-tramite';
import { ChipEstadoTramite } from './carga-documentos/ChipEstadoTramite';
import { esTramiteCompleto, FaltantesTramite } from './carga-documentos/FaltantesTramite';
import { AvisoLoteActivo } from './carga-documentos/AvisoLoteActivo';
import { PestanaZip } from './carga-documentos/PestanaZip';
import { VistaAnalizando } from './carga-documentos/VistaAnalizando';
import { useCargaZip } from './carga-documentos/useCargaZip';
import { ZonaSueltaTramite } from './carga-documentos/ZonaSueltaTramite';
import { ErrorCargaDocumentos, type ZipListo } from '@/lib/tramites/carga-documentos/zip';
import {
  enviarLotePorTramite,
  ErrorEnvioLote,
  iniciarConTexto,
} from '@/lib/tramites/carga-documentos/enviar';
import { TEXTO_CANCELAR_FALLA, TEXTO_NO_CANCELABLE } from '@/lib/tramites/carga-documentos/lote';

/**
 * Épica #14676 · HU 5.1 y 5.2 — ventana de la carga masiva de documentos entre trámites.
 *
 * Modal normal (no lateral) con el título «Cargar documentos · N trámites», la ayuda de formatos y las
 * pestañas «Por trámite» / «Zip con plantilla». HU 5.2: la pestaña «Por trámite» muestra una fila por
 * trámite con lo que le falta y su zona de suelta; los archivos quedan atados a su fila (en memoria) y
 * «Analizar documentos» se habilita con al menos uno. El zip y la plantilla (HU 5.3) y el envío con el
 * análisis en segundo plano (HU 5.4) llegan después: aquí «Analizar» entrega los archivos por trámite a
 * `onAnalizar`. Es una pieza NUEVA y aparte: no usa ni modifica la carga masiva de dentro del trámite
 * (DocumentChecklist, BatchDropzone, BatchReviewPanel).
 *
 * Los faltantes salen de la fuente tipada (`fuente.ts`): hoy la HTTP real (`POST …/carga-documentos/faltantes`).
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
  /** Aviso: el análisis «Por trámite» ya quedó en cola; recibe los archivos enviados (clave = id de instancia). */
  onAnalizar?: (porTramite: ArchivosPorTramite) => void;
  /** Aviso: el análisis del zip ya quedó en cola; recibe el zip ya subido. */
  onAnalizarZip?: (zip: ZipListo) => void;
  /**
   * HU 5.4: el lote quedó en cola (se creó, se subieron los archivos y se llamó a `iniciar`). Quien monta la
   * ventana la cierra y muestra la tarjeta flotante de ese lote.
   */
  onLoteIniciado?: (loteId: string, tenantId?: string) => void;
  /** HU 5.4: 409 `lote_activo` → «Retomar»: abre la tarjeta del lote que ya existe. */
  onRetomarLote?: (loteId: string, tenantId?: string) => void;
  /** Sin enlaces a `/tramites/{id}` (el OT no tiene acceso a ese listado y lo redirigiría). */
  sinEnlaces?: boolean;
}

/** HU 5.4: estado del envío tras «Analizar documentos». */
type EstadoEnvio =
  | { estado: 'reposo' }
  | { estado: 'enviando'; hechos: number; total: number }
  | { estado: 'error'; mensaje: string; loteActivoId?: string };

const nuevaClave = () =>
  typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function'
    ? crypto.randomUUID()
    : `lote-${Date.now()}-${Math.random().toString(36).slice(2)}`;

type EstadoFaltantes =
  { estado: 'cargando' } | { estado: 'error' } | { estado: 'lleno'; items: ItemFaltantes[] };

type IdPestana = 'por-tramite' | 'zip';

/**
 * Ayuda de la pestaña «Por trámite»: el nombre del archivo es libre. El tipo sale del nombre, del OCR o se elige en la
 * revisión; nada se adjunta sin confirmar. Un nombre que diga el tipo evita depender del OCR.
 */
export const TEXTO_AYUDA_NOMBRE_ARCHIVO =
  'Nombra los archivos como quieras: reconocemos cada documento y lo revisas antes de cargar. Si el nombre dice qué es, va más rápido.';

/** Filas que se pintan de una vez; el resto se agrega con «Mostrar más» para mantener fluida la lista. */
const FILAS_POR_TANDA = 25;

function useFaltantes(ids: readonly string[], activo: boolean, tenantId?: string) {
  const [estado, setEstado] = useState<EstadoFaltantes>({ estado: 'cargando' });
  const [intento, setIntento] = useState(0);
  const clave = ids.join('|');

  useEffect(() => {
    if (!activo) return;
    const ctl = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect -- reinicia al abrir o reintentar
    setEstado({ estado: 'cargando' });
    obtenerFuenteCargaDocumentos()
      .obtenerFaltantes(clave ? clave.split('|') : [], ctl.signal, tenantId)
      .then((r) => {
        if (!ctl.signal.aborted) setEstado({ estado: 'lleno', items: r.items });
      })
      .catch(() => {
        if (!ctl.signal.aborted) setEstado({ estado: 'error' });
      });
    return () => ctl.abort();
  }, [clave, activo, intento, tenantId]);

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
const COLUMNAS = [
  { id: 'tramite', texto: 'Trámite', ancho: 'lg:w-[34%]' },
  { id: 'falta', texto: 'Qué falta', ancho: 'lg:w-[36%]' },
  { id: 'documentos', texto: 'Documentos', ancho: 'lg:w-[30%]' },
] as const;
/** Desde cuántos trámites se muestra el resumen sobre la tabla (en cargas pequeñas estorba). */
const MIN_TRAMITES_RESUMEN = 6;
/** Celda en lista (tabla real) y en tarjeta (celular): sin etiquetas «etiqueta ··· valor», las 3 celdas se apilan. */
const CELDA =
  'border-y px-3.5 py-2.5 align-top max-lg:block max-lg:rounded-none! max-lg:border-0! max-lg:bg-transparent! max-lg:px-0 max-lg:py-1.5 max-lg:text-left';
const BOTON_PAGINA =
  'self-start rounded-lg border border-[var(--border-strong)] px-3 py-2 text-xs font-semibold text-foreground transition hover:bg-secondary focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand max-lg:min-h-11!';
/** Subrayado de las pestañas alineado sin tocar `SectionTabs`: la línea gris es una sola y la activa se pinta por dentro. */
const PESTANAS_ALINEADAS =
  '[&_.kit-pestanas]:border-b [&_.kit-pestanas]:border-[var(--kit-gris)] [&_.kit-pestana]:border-b-0! [&_.kit-pestana--activa]:shadow-[inset_0_-3px_0_var(--kit-azul-texto)]';

export const textoResumenTramites = (n: number, conArchivos: number, completos: number) =>
  `${n} trámites · ${conArchivos} con documentos añadidos · ${completos} completos`;

function PestanaPorTramite({
  tramites,
  faltantes,
  onReintentar,
  archivos,
  errores,
  esSuperAdmin,
  sinEnlaces,
  onAgregar,
  onQuitar,
}: {
  tramites: readonly TramiteMarcado[];
  faltantes: EstadoFaltantes;
  onReintentar: () => void;
  archivos: ArchivosPorTramite;
  errores: Readonly<Record<string, readonly string[]>>;
  esSuperAdmin: boolean;
  sinEnlaces: boolean;
  onAgregar: (instanceId: string, nuevos: File[]) => void;
  onQuitar: (instanceId: string, indice: number) => void;
}) {
  const [visibles, setVisibles] = useState(FILAS_POR_TANDA);

  if (faltantes.estado === 'cargando') {
    return <VehicleLoader label="Buscando lo que falta en tus trámites…" />;
  }
  if (faltantes.estado === 'error') {
    return (
      <div className="flex flex-col items-start gap-3">
        <InlineAlert tone="error" title="No se pudieron consultar los documentos pendientes">
          Revisa tu conexión e inténtalo de nuevo.
        </InlineAlert>
        <button type="button" onClick={onReintentar} className={BOTON_PAGINA}>
          Reintentar
        </button>
      </div>
    );
  }
  const porId = new Map(faltantes.items.map((i) => [i.instanceId, i] as const));
  if (tramites.length === 0) {
    return <p className="text-sm text-muted-foreground">No hay trámites para cargar.</p>;
  }
  const filas = tramites.slice(0, visibles);
  const restantes = tramites.length - filas.length;
  const completos = tramites.filter((t) => {
    const it = porId.get(t.id);
    return !!it && esTramiteCompleto(it.faltantes);
  }).length;
  const conArchivos = tramites.filter((t) => (archivos[t.id]?.length ?? 0) > 0).length;
  const hayFlito = faltantes.items.some((i) => i.yaCargados.some((d) => d.esFlito));
  return (
    <div className="flex flex-col gap-3">
      <p className="m-0 flex items-start gap-1.5 text-xs text-muted-foreground" data-testid="ayuda-nombre-archivo">
        <Icono nombre="destello" className="mt-px h-3.5 w-3.5 shrink-0 text-flit-brand" />
        <span>{TEXTO_AYUDA_NOMBRE_ARCHIVO}</span>
      </p>
      {tramites.length >= MIN_TRAMITES_RESUMEN ? (
        <p className="m-0 text-xs text-muted-foreground" data-testid="resumen-tramites">
          {textoResumenTramites(tramites.length, conArchivos, completos)}
        </p>
      ) : null}
      <div className={TABLA_TARJETA_CLS}>
        <table
          className={`w-full border-separate border-spacing-y-0 text-left text-xs lg:table-fixed ${TABLA_MOVIL_TABLE_CLS}`}
        >
          <caption className="sr-only">
            Trámites de la carga, lo que les falta y la zona para soltar sus documentos
          </caption>
          <thead className={TABLA_MOVIL_THEAD_CLS}>
            <tr>
              {COLUMNAS.map((col) => (
                <th
                  key={col.id}
                  scope="col"
                  className={`${TABLA_HEADER_CELL_CLS} ${col.ancho}`}
                  style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
                >
                  {col.texto}
                </th>
              ))}
            </tr>
          </thead>
          <tbody className={TABLA_MOVIL_TBODY_CLS}>
            {filas.map((t) => {
              const item = porId.get(t.id);
              const href = sinEnlaces ? null : hrefTramite(t.id, t.tenantId, esSuperAdmin);
              const completo = !!item && esTramiteCompleto(item.faltantes);
              // La fila del listado puede no traer la placa (sale de los datos del vehículo); /faltantes sí la trae.
              const placa = t.placa ?? item?.placa ?? null;
              const tipo = t.tipoNombre ? (
                <span className="text-xs text-[color:var(--di-text-secondary)] max-lg:order-5">
                  {t.tipoNombre}
                </span>
              ) : null;
              return (
                <tr
                  key={t.id}
                  data-completo={completo ? 'true' : undefined}
                  className={`${TABLA_ROW_HOVER_CLS} ${TABLA_MOVIL_ROW_CLS} max-lg:hover:bg-[var(--table-row-hover)]`}
                >
                  <td className={CELDA} style={BORDE_FILA}>
                    <div className="flex flex-wrap items-center gap-x-2 gap-y-1">
                      <span className="text-sm font-bold text-foreground max-lg:order-1">
                        {href ? (
                          <a
                            href={href}
                            target="_blank"
                            rel="noopener noreferrer"
                            aria-label={`Abrir el trámite ${t.referenceNumber} en una pestaña nueva`}
                            className="inline-flex items-center gap-1 hover:underline focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand max-lg:min-h-11"
                          >
                            {t.referenceNumber}
                            <Icono nombre="ojo" className="h-3.5 w-3.5" />
                          </a>
                        ) : (
                          t.referenceNumber
                        )}
                      </span>
                      {placa ? (
                        <span className="max-lg:order-4">
                          <Placa placa={placa} />
                        </span>
                      ) : null}
                      {tipo}
                      <ChipEstadoTramite
                        estado={t.estado}
                        className="max-lg:order-2 max-lg:ml-auto"
                      />
                      <span
                        aria-hidden="true"
                        className="hidden h-0 basis-full max-lg:order-3 max-lg:block"
                      />
                    </div>
                  </td>
                  <td
                    className={`${CELDA} ${completo ? 'text-[color:var(--di-text-secondary)]' : ''}`}
                    style={BORDE_FILA}
                  >
                    {item ? (
                      <FaltantesTramite faltantes={item.faltantes} yaCargados={item.yaCargados} hrefTramite={href} />
                    ) : (
                      <span className="text-xs text-muted-foreground">
                        No se pudo calcular lo que falta. Puedes cargar igual.
                      </span>
                    )}
                  </td>
                  <td className={CELDA} style={BORDE_FILA}>
                    <ZonaSueltaTramite
                      tramiteId={t.referenceNumber}
                      archivos={archivos[t.id] ?? []}
                      errores={errores[t.id] ?? []}
                      soloReemplazo={completo}
                      onAgregar={(nuevos) => onAgregar(t.id, nuevos)}
                      onQuitar={(i) => onQuitar(t.id, i)}
                    />
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
      {restantes > 0 ? (
        <button
          type="button"
          onClick={() => setVisibles((v) => v + FILAS_POR_TANDA)}
          className={BOTON_PAGINA}
        >
          Mostrar más trámites ({restantes} restantes)
        </button>
      ) : null}
      {hayFlito ? (
        <p className="m-0 flex items-center gap-1 text-xs text-muted-foreground">
          <Icono nombre="candado" className="h-3 w-3 shrink-0" etiqueta="Candado" /> = cargado por
          FLITO; no se reemplaza.
        </p>
      ) : null}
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
  onAnalizar,
  onAnalizarZip,
  onLoteIniciado,
  onRetomarLote,
  sinEnlaces,
}: CargaDocumentosModalProps) {
  const [pestana, setPestana] = useState<IdPestana>('por-tramite');
  const [archivos, setArchivos] = useState<ArchivosPorTramite>({});
  const [errores, setErrores] = useState<Record<string, readonly string[]>>({});
  const [confirmandoSalida, setConfirmandoSalida] = useState(false);
  const ids = tramites.map((t) => t.id);
  // El Super Admin trabaja con la compañía de la carga (X-Tenant-Id); el resto lo impone su JWT.
  const tenantId = companiaNombre ? (tramites[0]?.tenantId ?? undefined) : undefined;
  const { estado, reintentar } = useFaltantes(ids, open, tenantId);
  const config = useConfig(open);
  const cargaZip = useCargaZip(ids, tenantId, config.maxZipMb);
  const n = tramites.length;
  const total = totalArchivos(archivos);
  const enZip = pestana === 'zip';
  const zipListo = cargaZip.zip.estado === 'listo' ? cargaZip.zip.zip : null;
  const hayCarga = enZip ? zipListo !== null : total > 0;
  const [envio, setEnvio] = useState<EstadoEnvio>({ estado: 'reposo' });
  const [cancelandoActivo, setCancelandoActivo] = useState(false);
  const [errorActivo, setErrorActivo] = useState<string | null>(null);
  const abortoEnvio = useRef<AbortController | null>(null);
  const enviando = envio.estado === 'enviando';
  const loteActivoId =
    envio.estado === 'error'
      ? envio.loteActivoId
      : cargaZip.zip.estado === 'error'
        ? cargaZip.zip.loteActivoId
        : undefined;

  // Si la ventana se desmonta a mitad del envío (p. ej. se navega), se corta y el lote a medias se cancela.
  useEffect(() => () => abortoEnvio.current?.abort(), []);

  /** HU 5.4 — «Analizar documentos»: crea/sube/inicia y deja el lote en la tarjeta flotante. */
  const analizar = async () => {
    if (enviando) return;
    const ctl = new AbortController();
    abortoEnvio.current = ctl;
    setErrorActivo(null);
    setEnvio({ estado: 'enviando', hechos: 0, total: enZip ? 0 : total });
    try {
      const fuente = obtenerFuenteCargaDocumentos();
      let loteId: string;
      if (enZip && zipListo) {
        await iniciarConTexto(fuente, zipListo.loteId, tenantId);
        loteId = zipListo.loteId;
        onAnalizarZip?.(zipListo);
      } else {
        loteId = await enviarLotePorTramite({
          fuente,
          instanceIds: ids,
          archivos,
          tenantId,
          claveIdempotencia: nuevaClave(),
          signal: ctl.signal,
          onProgreso: (hechos, totalArchivos) => {
            if (!ctl.signal.aborted) setEnvio({ estado: 'enviando', hechos, total: totalArchivos });
          },
        });
        onAnalizar?.(archivos);
      }
      if (ctl.signal.aborted) return;
      onLoteIniciado?.(loteId, tenantId);
      onClose();
    } catch (e) {
      if (ctl.signal.aborted) return;
      setEnvio(
        e instanceof ErrorEnvioLote
          ? { estado: 'error', mensaje: e.message, loteActivoId: e.loteActivoId }
          : { estado: 'error', mensaje: 'No se pudo subir los documentos. Inténtalo de nuevo.' },
      );
    }
  };

  /** HU 5.4 — 409 `lote_activo` → «Cancelar y empezar de nuevo». */
  const cancelarYEmpezar = async () => {
    if (!loteActivoId) return;
    setCancelandoActivo(true);
    setErrorActivo(null);
    try {
      await obtenerFuenteCargaDocumentos().cancelarLote(loteActivoId, tenantId);
      setEnvio({ estado: 'reposo' });
      cargaZip.reiniciar();
    } catch (e) {
      const err = e instanceof ErrorCargaDocumentos ? e : null;
      if (err?.status === 404) {
        setEnvio({ estado: 'reposo' });
        cargaZip.reiniciar();
      } else
        setErrorActivo(
          err?.codigo === 'lote_no_cancelable' ? TEXTO_NO_CANCELABLE : TEXTO_CANCELAR_FALLA,
        );
    } finally {
      setCancelandoActivo(false);
    }
  };

  const retomar = () => {
    if (!loteActivoId) return;
    onRetomarLote?.(loteActivoId, tenantId);
    onClose();
  };

  /** «Salir» con confirmación: lo subido se descarta; si el zip ya creó un lote, se cancela. */
  const salir = () => {
    cargaZip.descartarLote();
    onClose();
  };

  const agregar = (instanceId: string, nuevos: File[]) => {
    const { aceptados, errores: rechazos } = clasificarArchivos(nuevos, archivos[instanceId] ?? [], config.maxAdjuntoMb);
    if (aceptados.length > 0) {
      setArchivos((prev) => ({ ...prev, [instanceId]: [...(prev[instanceId] ?? []), ...aceptados] }));
    }
    setErrores((prev) => ({ ...prev, [instanceId]: rechazos }));
  };

  const quitar = (instanceId: string, indice: number) => {
    setArchivos((prev) => {
      const fila = (prev[instanceId] ?? []).filter((_, i) => i !== indice);
      const resto = Object.fromEntries(Object.entries(prev).filter(([k]) => k !== instanceId));
      return fila.length > 0 ? { ...resto, [instanceId]: fila } : resto;
    });
    setErrores((prev) => ({ ...prev, [instanceId]: [] }));
  };

  const pedirCierre = () => {
    if (total > 0 || zipListo || cargaZip.zip.estado === 'subiendo') setConfirmandoSalida(true);
    else onClose();
  };

  // La fila del listado puede no traer la placa (sale de los datos del vehículo); /faltantes sí la trae. La vista previa del
  // zip la usa para nombrar la carpeta igual que la plantilla que descarga el servidor.
  const placasFaltantes = new Map(estado.estado === 'lleno' ? estado.items.map((i) => [i.instanceId, i.placa] as const) : []);
  const tramitesZip = tramites.map((t) => (t.placa ? t : { ...t, placa: placasFaltantes.get(t.id) ?? null }));

  const tabs: SectionTab<IdPestana>[] = [
    {
      id: 'por-tramite',
      label: 'Por trámite',
      content: (
        <PestanaPorTramite
          tramites={tramites}
          faltantes={estado}
          onReintentar={reintentar}
          archivos={archivos}
          errores={errores}
          esSuperAdmin={!!companiaNombre}
          sinEnlaces={!!sinEnlaces}
          onAgregar={agregar}
          onQuitar={quitar}
        />
      ),
    },
    {
      id: 'zip',
      label: 'Zip con plantilla',
      content: (
        <PestanaZip
          tramites={tramitesZip}
          plantilla={cargaZip.plantilla}
          zip={cargaZip.zip}
          limiteMb={cargaZip.limiteMb}
          onDescargar={cargaZip.descargarPlantilla}
          onSubir={cargaZip.subir}
          onQuitar={() => void cargaZip.quitar()}
          quitando={cargaZip.quitando}
          errorQuitar={cargaZip.errorQuitar}
        />
      ),
    },
  ];

  return (
    <Modal
      open={open}
      onClose={pedirCierre}
      busy={enviando}
      title={tituloVentana(n)}
      icono="nube-subir"
      size="xl"
      description={
        <>
          PDF, JPG, PNG o WEBP · hasta {config.maxAdjuntoMb} MB por archivo
          {companiaNombre ? (
            <span className="mt-0.5 block font-semibold">Compañía: {companiaNombre}</span>
          ) : null}
        </>
      }
      footer={
        <div className="flex flex-col gap-2">
          {enviando ? (
            <p className="text-xs text-muted-foreground" aria-live="polite">
              Enviando tus documentos a analizar…
            </p>
          ) : confirmandoSalida ? (
            <div role="alertdialog" aria-label="Confirmar salida" className="flex flex-wrap items-center justify-between gap-3">
              <p className="text-sm font-semibold text-foreground">
                Si sales, se descartan los archivos que subiste. ¿Salir?
              </p>
              <div className="flex gap-2">
                <button
                  type="button"
                  onClick={() => setConfirmandoSalida(false)}
                  className="rounded-lg border border-[var(--border-strong)] px-4 py-2 text-sm font-semibold text-foreground transition hover:bg-secondary focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand max-lg:min-h-11!"
                >
                  Seguir aquí
                </button>
                <button
                  type="button"
                  onClick={salir}
                  className="rounded-lg bg-flit-brand px-4 py-2 text-sm font-semibold text-white transition hover:opacity-90 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand max-lg:min-h-11!"
                >
                  Salir
                </button>
              </div>
            </div>
          ) : (
            <div className="flex flex-wrap items-center justify-between gap-3">
              <p className="text-xs text-muted-foreground" aria-live="polite">
                {enZip
                  ? zipListo
                    ? 'Zip listo para analizar.'
                    : 'Sube el zip para continuar.'
                  : total > 0
                    ? `${total} archivo${total === 1 ? '' : 's'} listo${total === 1 ? '' : 's'} para analizar.`
                    : 'Suelta al menos un archivo para continuar.'}
              </p>
              <div className="flex gap-2">
                <button
                  type="button"
                  onClick={pedirCierre}
                  className="rounded-lg border border-[var(--border-strong)] px-4 py-2 text-sm font-semibold text-foreground transition hover:bg-secondary focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand max-lg:min-h-11!"
                >
                  Volver
                </button>
                <button
                  type="button"
                  disabled={!hayCarga}
                  onClick={() => void analizar()}
                  className="inline-flex items-center gap-1.5 rounded-lg bg-flit-brand px-4 py-2 text-sm font-semibold text-white transition hover:opacity-90 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand disabled:cursor-not-allowed disabled:opacity-50 max-lg:min-h-11!"
                >
                  <Icono nombre="nube-subir" className="h-4 w-4" />
                  Analizar documentos
                </button>
              </div>
            </div>
          )}
        </div>
      }
    >
      {envio.estado === 'enviando' ? (
        <VistaAnalizando hechos={envio.hechos} total={envio.total} />
      ) : (
        <div className="flex flex-col gap-4 pb-2">
          {loteActivoId ? (
            <AvisoLoteActivo
              ocupado={cancelandoActivo}
              error={errorActivo}
              onRetomar={retomar}
              onCancelarYEmpezar={() => void cancelarYEmpezar()}
            />
          ) : envio.estado === 'error' ? (
            <InlineAlert tone="error">{envio.mensaje}</InlineAlert>
          ) : null}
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
          <div className={PESTANAS_ALINEADAS}>
            <SectionTabs
              tabs={tabs}
              active={pestana}
              onChange={setPestana}
              ariaLabel="Forma de cargar los documentos"
            />
          </div>
        </div>
      )}
    </Modal>
  );
}
