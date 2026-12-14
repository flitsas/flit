'use client';

import { memo, useEffect, useId, useRef, useState } from 'react';
import { Cargador } from '@flit/ui/Loader';
import { Icono } from '@flit/ui/Icono';
import {
  chipDe,
  etiquetaTipoDocumento,
  etiquetaTramite,
  formatearTamano,
  nombreCortoTipo,
  tipoAsignadoPorDescarte,
  nombreNoCoincideConTipo,
  puedeVerArchivo,
  TEXTO_VER,
  TEXTO_VER_ABRIENDO,
  textoErrorVer,
  TEXTO_NOMBRE_NO_COINCIDE,
  textoMotivo,
  type FaltanteRevision,
  type ItemRevision,
  type OpcionTipo,
  type TramiteRevision,
} from '@/lib/tramites/carga-documentos/revision';
import { obtenerFuenteCargaDocumentos } from '@/lib/tramites/carga-documentos/fuente';
import { TIPO_LOTE_LICENCIAS } from '@/lib/tramites/carga-documentos/lote';
import { cotejoDeItem, textoAsignadoPor } from '@/lib/tramites/carga-documentos/licencias-fila';
import { TEXTO_ASIGNAR_A_TRAMITE, TEXTO_YA_TIENE_UNA_OPCION } from '@/lib/tramites/carga-documentos/licencias';
import { CotejoCoincide, CotejoDifiere, CotejoSalvoUnCaracter } from '@/components/shared/CotejoLicencia';
import { registrarUrlVer } from '@/lib/tramites/carga-documentos/urls-ver';
import { ChipRevisionCarga } from './ChipRevisionCarga';
import { AccionConflictoFila } from './ConflictosCarga';

const SELECT_CLS =
  'min-h-11 w-full rounded-[9px] border border-[color:var(--di-border-control)] bg-[color:var(--di-surface-elevated)] px-3 text-sm ' +
  'text-[color:var(--di-text-primary)] outline-none transition focus:border-[color:var(--di-action)] focus:shadow-[var(--kit-sombra)] ' +
  'disabled:cursor-not-allowed disabled:opacity-60';

export interface FilaArchivoRevisionProps {
  /** Lote y compañía de trabajo para «Ver»; sin lote no hay botón. */
  loteId?: string;
  tenantId?: string;
  item: ItemRevision;
  /** Trámite del grupo (null en «Carpeta sin trámite»). */
  tramite: TramiteRevision | null;
  /** Todos los trámites de la carga: las opciones de «Asignar a trámite». */
  tramites: readonly TramiteRevision[];
  ocrHabilitado: boolean;
  deshabilitado: boolean;
  onMarcar: (archivoId: string, incluir: boolean) => void;
  onTipo: (archivoId: string, docTipo: string) => void;
  onTramite: (archivoId: string, instanceId: string) => void;
}

function Fila({ loteId, tenantId, item, tramite, tramites, ocrHabilitado, deshabilitado, onMarcar, onTipo, onTramite }: FilaArchivoRevisionProps) {
  const uid = useId();
  const [viendo, setViendo] = useState(false);
  const [errorVer, setErrorVer] = useState<string | null>(null);
  const montada = useRef(true);
  useEffect(() => {
    montada.current = true;
    return () => {
      montada.current = false;
    };
  }, []);
  const puedeVer = !!loteId && puedeVerArchivo(item);

  const ver = async () => {
    if (!loteId || viendo) return;
    setViendo(true);
    setErrorVer(null);
    // La pestaña se abre ANTES del await (con el clic aún vigente) para que el navegador no la bloquee.
    let pestana: Window | null = null;
    try {
      pestana = window.open('', '_blank');
      if (pestana) pestana.opener = null;
    } catch {
      pestana = null;
    }
    try {
      const blob = await obtenerFuenteCargaDocumentos(item.licencia ? TIPO_LOTE_LICENCIAS : undefined).obtenerContenidoArchivo(loteId, item.archivoId, undefined, tenantId);
      const url = URL.createObjectURL(blob);
      if (pestana) pestana.location.href = url;
      else window.open(url, '_blank', 'noopener,noreferrer');
      registrarUrlVer(url);
    } catch (e) {
      pestana?.close();
      if (montada.current) setErrorVer(textoErrorVer(e as { status?: number; codigo?: string | null; message?: string }));
    } finally {
      if (montada.current) setViendo(false);
    }
  };
  const motivoId = `${uid}-motivo`;
  // Licencias del OT (HU #15067): sin tipo ni «¿Tipo correcto?»; con «Se asignó por…» y cotejo placa/VIN.
  const esLicencia = !!item.licencia;
  const asignadoPor = esLicencia && item.instanceId ? textoAsignadoPor(item.licencia?.asignadoPor) : '';
  const cotejo = esLicencia ? cotejoDeItem(item) : null;
  const opciones: readonly OpcionTipo[] = tramite?.opcionesTipo ?? [];
  const faltantes: readonly FaltanteRevision[] = tramite?.faltantes ?? [];
  const chip = chipDe(item, ocrHabilitado, opciones, faltantes);
  const motivo = textoMotivo(item, chip);
  const tipo = item.docTipo ? etiquetaTipoDocumento(item.docTipo, tramite, tramites) : null;
  const nombreRaro = !esLicencia && nombreNoCoincideConTipo(item, tramite, tramites);
  const tamano = formatearTamano(item.tamanoBytes);
  const elegirTipo = item.puedeElegirTipo && opciones.length > 0;
  const esBolsa = !!opciones.find((o) => o.docTipo === item.docTipo)?.esBolsa;
  const porDescarte = !esLicencia && item.motivoCodigo === 'ya_cargado' && !!item.conflicto && !esBolsa && tipoAsignadoPorDescarte(item, tramite, tramites);
  const tipoFuera = !!item.docTipo && !opciones.some((o) => o.docTipo === item.docTipo);

  return (
    <li
      data-testid="fila-archivo-revision"
      data-archivo={item.archivoId}
      className="grid grid-cols-[2.75rem_minmax(0,1fr)] gap-x-1 gap-y-1 border-t border-[color:var(--di-border)] px-2 py-2 sm:grid-cols-[2.75rem_minmax(0,1fr)_minmax(0,22rem)] sm:gap-x-3"
    >
      <label className="flex h-11 w-11 cursor-pointer items-center justify-center">
        <input
          type="checkbox"
          checked={item.marcado}
          disabled={!item.marcable || deshabilitado}
          onChange={(e) => onMarcar(item.archivoId, e.target.checked)}
          aria-label={`Cargar ${item.nombre}`}
          aria-describedby={motivo ? motivoId : undefined}
          className="h-5 w-5 cursor-pointer accent-[var(--di-action)] disabled:cursor-not-allowed"
        />
      </label>
      <div className="min-w-0 py-1.5">
        <p
          title={item.nombre}
          className="m-0 truncate text-sm font-semibold text-[color:var(--di-text-primary)]"
          data-testid="nombre-archivo-revision"
        >
          {item.nombre}
        </p>
        <div className="mt-0.5 flex flex-wrap items-center gap-x-2 gap-y-1">
          {tamano ? <span className="text-xs text-[color:var(--di-text-tertiary)]">{tamano}</span> : null}
          {puedeVer ? (
            <button
              type="button"
              data-testid="boton-ver-archivo"
              aria-label={`Ver ${item.nombre}`}
              disabled={viendo}
              onClick={() => void ver()}
              className="inline-flex min-h-6 items-center gap-1 rounded-[7px] px-1.5 text-xs font-semibold text-[color:var(--di-action)] outline-none transition hover:underline focus-visible:shadow-[var(--kit-sombra)] disabled:cursor-not-allowed disabled:opacity-60 max-lg:min-h-11!"
            >
              {viendo ? <Cargador className="h-4! w-4!" /> : <Icono nombre="ojo" size={14} />}
              {viendo ? TEXTO_VER_ABRIENDO : TEXTO_VER}
            </button>
          ) : null}
          {chip.label ? <ChipRevisionCarga chip={chip} /> : null}
          {porDescarte ? <ChipRevisionCarga chip={{ label: '¿Tipo correcto?', tone: 'warning' }} /> : null}
        </div>
        {asignadoPor ? (
          <p data-testid="asignado-por" className="m-0 mt-0.5 text-xs text-[color:var(--di-text-tertiary)]">
            {asignadoPor}
          </p>
        ) : null}
        {cotejo ? (
          <div data-testid="cotejo-fila">
            <CotejoDifiere cotejo={cotejo} textoRevisa={null} />
            <CotejoSalvoUnCaracter cotejo={cotejo} />
            <CotejoCoincide cotejo={cotejo} />
          </div>
        ) : null}
        {!esLicencia && (!elegirTipo || (item.carpeta && !tramite)) ? (
          <p className="m-0 mt-0.5 text-xs text-[color:var(--di-text-tertiary)] [overflow-wrap:anywhere]">
            {!elegirTipo ? (tipo ? <>Tipo: {tipo}</> : <>Sin tipo asignado</>) : null}
            {item.carpeta && !tramite ? <>{!elegirTipo ? ' · ' : ''}Carpeta {item.carpeta}</> : null}
          </p>
        ) : null}
        {motivo ? (
          <p id={motivoId} className="mt-0.5 text-xs text-[color:var(--di-text-secondary,var(--di-text-tertiary))] [overflow-wrap:anywhere]">
            {motivo}
          </p>
        ) : null}
        {nombreRaro ? (
          <p
            data-testid="aviso-nombre-tipo"
            className="m-0 mt-0.5 text-xs font-semibold text-[color:var(--badge-warning-fg)] [overflow-wrap:anywhere]"
          >
            {TEXTO_NOMBRE_NO_COINCIDE}
          </p>
        ) : null}
        {errorVer ? (
          <p
            role="alert"
            data-testid="error-ver-archivo"
            className="m-0 mt-0.5 text-xs font-semibold text-[color:var(--badge-danger-fg)] [overflow-wrap:anywhere]"
          >
            {errorVer}
          </p>
        ) : null}
        <AccionConflictoFila
          item={item}
          tramite={tramite}
          deshabilitado={deshabilitado}
          onMarcar={onMarcar}
          porDescarte={porDescarte}
          discreto={esLicencia}
          tipoLegible={tipo ? nombreCortoTipo(tipo) : null}
        />
      </div>
      {item.puedeElegirTramite || elegirTipo ? (
        <div className="col-start-2 flex flex-col gap-2 pb-1 sm:col-start-3">
          {item.puedeElegirTramite ? (
            <select
              aria-label={`Asignar ${item.nombre} a un trámite`}
              value={item.instanceId ?? ''}
              disabled={deshabilitado}
              onChange={(e) => e.target.value && onTramite(item.archivoId, e.target.value)}
              className={SELECT_CLS}
            >
              <option value="" disabled>
                {TEXTO_ASIGNAR_A_TRAMITE}
              </option>
              {tramites.map((t) => (
                <option key={t.instanceId} value={t.instanceId}>
                  {etiquetaTramite(t)}
                  {esLicencia && t.licenciaVigente ? TEXTO_YA_TIENE_UNA_OPCION : ''}
                </option>
              ))}
            </select>
          ) : null}
          {elegirTipo ? (
            <select
              aria-label={`Elegir tipo para ${item.nombre}`}
              title={tipo ?? undefined}
              value={item.docTipo ?? ''}
              disabled={deshabilitado}
              onChange={(e) => e.target.value && onTipo(item.archivoId, e.target.value)}
              className={SELECT_CLS}
            >
              <option value="" disabled>
                Elegir tipo…
              </option>
              {tipoFuera ? (
                <option value={item.docTipo!} title={tipo ?? undefined}>
                  {tipo ? nombreCortoTipo(tipo) : tipo}
                </option>
              ) : null}
              {opciones.map((o) => (
                <option key={o.docTipo} value={o.docTipo} title={o.label}>
                  {nombreCortoTipo(o.label)}
                </option>
              ))}
            </select>
          ) : null}
        </div>
      ) : null}
    </li>
  );
}

/** Memoizada: marcar un archivo solo repinta esa fila (los demás ítems conservan su referencia). */
export const FilaArchivoRevision = memo(Fila);
