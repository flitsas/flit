'use client';

import { memo, useId } from 'react';
import { ChevronDown, ChevronRight } from 'lucide-react';
import { Icono } from '@flit/ui/Icono';
import { TABLA_HEADER_BG, TABLA_HEADER_FG } from '@flit/ui/table-styles';
import {
  esDudosoPorRevisar,
  esMarcableEnBloque,
  estadoCompletoTramite,
  etiquetaTramite,
  nombreTipoTramite,
  obligatoriosQueQuedan,
  textoPorRevisarUnoAUno,
  TEXTO_CARPETA_SIN_TRAMITE,
  TEXTO_CARPETA_SIN_TRAMITE_AYUDA,
  textoYaCompleto,
  type ItemRevision,
  type TramiteRevision,
} from '@/lib/tramites/carga-documentos/revision';
import { TEXTO_SIN_ASIGNAR, TEXTO_SIN_ASIGNAR_AYUDA } from '@/lib/tramites/carga-documentos/licencias';
import { AvisoDeTramite } from './ConflictosCarga';
import { FilaArchivoRevision } from './FilaArchivoRevision';

export interface GrupoRevisionProps {
  /** Lote y compañía de trabajo: el botón «Ver» de cada fila pide el archivo con ellos. */
  loteId?: string;
  tenantId?: string;
  /** null = «Carpeta sin trámite». */
  tramite: TramiteRevision | null;
  archivos: readonly ItemRevision[];
  tramites: readonly TramiteRevision[];
  ocrHabilitado: boolean;
  abierto: boolean;
  deshabilitado: boolean;
  onAlternar: (clave: string) => void;
  onMarcar: (archivoId: string, incluir: boolean) => void;
  onTipo: (archivoId: string, docTipo: string) => void;
  onTramite: (archivoId: string, instanceId: string) => void;
  /** `licencias`: lote de licencias del OT (sin tipos ni «Falta»; el grupo sin trámite se llama «Sin asignar»). */
  variante?: 'licencias';
}

export const CLAVE_SIN_TRAMITE = '__sin_tramite__';

function Grupo({ loteId, tenantId, tramite, archivos, tramites, ocrHabilitado, abierto, deshabilitado, onAlternar, onMarcar, onTipo, onTramite, variante }: GrupoRevisionProps) {
  const lic = variante === 'licencias';
  const uid = useId();
  const tituloId = `${uid}-t`;
  const panelId = `${uid}-p`;
  const clave = tramite?.instanceId ?? CLAVE_SIN_TRAMITE;
  const marcados = archivos.filter((a) => a.marcado).length;
  const quedan = tramite && !lic ? obligatoriosQueQuedan(tramite, archivos) : [];
  const vacio = archivos.length === 0;

  const titulo = tramite ? etiquetaTramite(tramite) : lic ? TEXTO_SIN_ASIGNAR : TEXTO_CARPETA_SIN_TRAMITE;
  const tipo = tramite && !lic ? nombreTipoTramite(tramite.procedureId) : '';
  const meta = tramite
    ? vacio
      ? 'Sin documentos en esta carga'
      : `${marcados} de ${archivos.length} ${archivos.length === 1 ? 'marcado' : 'marcados'}`
    : lic
      ? `${archivos.length} ${archivos.length === 1 ? 'licencia' : 'licencias'} sin asignar`
      : `${archivos.length} ${archivos.length === 1 ? 'archivo' : 'archivos'} sin asignar`;
  const estadoCompleto = tramite && !lic ? estadoCompletoTramite(tramite, archivos) : null;
  const yaCompleto = estadoCompleto === 'ya_completo';
  const completo = estadoCompleto === 'completo';
  const faltan =
    !tramite || estadoCompleto !== 'faltan'
      ? ''
      : `Falta: ${quedan
          .slice(0, 3)
          .map((f) => f.label)
          .join(', ')}${quedan.length > 3 ? ` y ${quedan.length - 3} más` : ''}`;
  const marcables = archivos.filter(esMarcableEnBloque);
  const todosMarcados = marcables.length > 0 && marcables.every((a) => a.marcado);
  const dudosos = archivos.filter(esDudosoPorRevisar).length;
  const marcarTodos = () =>
    todosMarcados
      ? archivos.filter((a) => a.marcado).forEach((a) => onMarcar(a.archivoId, false))
      : marcables.filter((a) => !a.marcado).forEach((a) => onMarcar(a.archivoId, true));
  const Chevron = abierto ? ChevronDown : ChevronRight;

  const cabecera = (
    <>
      {vacio ? null : <Chevron className="h-4 w-4 shrink-0" aria-hidden="true" />}
      <span className="min-w-0 flex-1 text-left">
        <span className="block text-sm font-bold [overflow-wrap:anywhere]">
          {titulo}
          {tipo ? <span className="font-normal opacity-80"> · {tipo}</span> : null}
        </span>
        <span className="block text-xs opacity-90">
          {meta}
          {faltan ? ` · ${faltan}` : ''}
          {yaCompleto ? ` · ${textoYaCompleto(archivos.length)}` : null}
          {completo ? (
            <>
              {' · '}
              <span className="inline-flex items-center gap-1 font-semibold">
                <Icono nombre="check" className="h-3.5 w-3.5" />
                Completo
              </span>
            </>
          ) : null}
        </span>
      </span>
    </>
  );

  return (
    <section
      aria-labelledby={tituloId}
      data-testid={tramite ? 'grupo-revision' : 'grupo-sin-tramite'}
      data-grupo={clave}
      className="overflow-clip rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)]"
    >
      <div className="flex items-center" style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}>
        <h3 id={tituloId} className="m-0 min-w-0 flex-1">
          {vacio ? (
            <div className="flex min-h-11 items-center gap-2 px-3 py-2">{cabecera}</div>
          ) : (
            <button
              type="button"
              aria-expanded={abierto}
              aria-controls={panelId}
              onClick={() => onAlternar(clave)}
              className="flex min-h-11! w-full items-center gap-2 px-3 py-2 focus:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-flit-brand"
            >
              {cabecera}
            </button>
          )}
        </h3>
        {tramite && (marcables.length > 0 || dudosos > 0) ? (
          <div className="mr-2 flex shrink-0 flex-wrap items-center justify-end gap-x-3 gap-y-1">
            {dudosos > 0 ? (
              <span data-testid="por-revisar-grupo" className="text-xs font-semibold">
                {textoPorRevisarUnoAUno(dudosos)}
              </span>
            ) : null}
            {marcables.length > 0 ? (
              <button
                type="button"
                disabled={deshabilitado}
                onClick={marcarTodos}
                data-testid="marcar-todos-grupo"
                aria-label={`${todosMarcados ? 'Desmarcar todos' : 'Marcar todos'} los documentos de ${titulo}`}
                className="rounded-lg border border-current px-3 py-1 text-xs font-semibold transition hover:bg-white/15 focus:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-flit-brand disabled:cursor-not-allowed disabled:opacity-60 max-lg:min-h-11!"
              >
                {todosMarcados ? 'Desmarcar todos' : 'Marcar todos'}
              </button>
            ) : null}
          </div>
        ) : null}
      </div>
      {abierto && !vacio ? (
        <div id={panelId}>
          {!tramite ? (
            <p className="px-3 py-2 text-xs text-[color:var(--di-text-tertiary)]">{lic ? TEXTO_SIN_ASIGNAR_AYUDA : TEXTO_CARPETA_SIN_TRAMITE_AYUDA}</p>
          ) : null}
          {tramite?.avisos.map((a) => (
            <div key={a.codigo + a.mensaje} className="px-2 pt-2">
              <AvisoDeTramite aviso={a} />
            </div>
          ))}
          <ul className="m-0 list-none p-0" aria-labelledby={tituloId}>
            {archivos.map((a) => (
              <FilaArchivoRevision
                key={a.archivoId}
                item={a}
                loteId={loteId}
                tenantId={tenantId}
                tramite={tramite}
                tramites={tramites}
                ocrHabilitado={ocrHabilitado}
                deshabilitado={deshabilitado}
                onMarcar={onMarcar}
                onTipo={onTipo}
                onTramite={onTramite}
              />
            ))}
          </ul>
        </div>
      ) : null}
      {vacio && tramite?.avisos.length ? (
        <div className="px-2 py-2">
          {tramite.avisos.map((a) => (
            <AvisoDeTramite key={a.codigo + a.mensaje} aviso={a} />
          ))}
        </div>
      ) : null}
    </section>
  );
}

const igualesArreglos = (a: readonly unknown[], b: readonly unknown[]) => a.length === b.length && a.every((x, i) => x === b[i]);

/** Memoizado con comparación por elemento: un grupo solo se repinta si cambió alguno de sus archivos o su plegado. */
export const GrupoRevision = memo(
  Grupo,
  (a, b) =>
    a.loteId === b.loteId &&
    a.tenantId === b.tenantId &&
    a.tramite === b.tramite &&
    a.abierto === b.abierto &&
    a.deshabilitado === b.deshabilitado &&
    a.ocrHabilitado === b.ocrHabilitado &&
    a.tramites === b.tramites &&
    a.onAlternar === b.onAlternar &&
    a.onMarcar === b.onMarcar &&
    a.onTipo === b.onTipo &&
    a.onTramite === b.onTramite &&
    a.variante === b.variante &&
    igualesArreglos(a.archivos, b.archivos),
);
