'use client';

import { useId, useRef, type ChangeEvent } from 'react';
import { Icono } from '@flit/ui/Icono';
import { Cargador } from '@flit/ui/Loader';
import { BarraProgreso } from '@flit/ui/BarraProgreso';
import { InlineAlert } from '@/components/atom/InlineAlert';
import { arbolPlantilla, resumenZip } from '@/lib/tramites/carga-documentos/zip';
import type { TramiteMarcado } from '@/lib/tramites/carga-documentos/tipos';
import type { EstadoPlantilla, EstadoZip } from './useCargaZip';

/**
 * Épica #14676 · HU 5.3 — pestaña «Zip con plantilla»: tres pasos, árbol de ejemplo, «Descargar plantilla»
 * y «Subir zip». Estados: vacío, cargando (plantilla / subida con progreso), error (con salida) y lleno.
 */
export interface PestanaZipProps {
  tramites: readonly TramiteMarcado[];
  plantilla: EstadoPlantilla;
  zip: EstadoZip;
  limiteMb: number;
  onDescargar: () => void;
  onSubir: (file: File) => void;
  onQuitar: () => void;
  /** HU 5.4: cancelando el lote en el servidor. */
  quitando?: boolean;
  errorQuitar?: string | null;
}

const BOTON_BASE =
  'inline-flex w-full items-center justify-center gap-1.5 sm:w-auto rounded-lg px-4 py-2 max-lg:min-h-11! text-sm font-semibold transition focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand disabled:cursor-not-allowed disabled:opacity-50 min-h-11';
const BOTON_SEC = `${BOTON_BASE} border border-[var(--border-strong)] text-foreground hover:bg-secondary`;
const BOTON_PRI = `${BOTON_BASE} bg-flit-brand text-white hover:opacity-90`;

export function PestanaZip({
  tramites,
  plantilla,
  zip,
  limiteMb,
  onDescargar,
  onSubir,
  onQuitar,
  quitando = false,
  errorQuitar = null,
}: PestanaZipProps) {
  const inputRef = useRef<HTMLInputElement>(null);
  const idAyuda = useId();
  const generando = plantilla.estado === 'generando';
  const subiendo = zip.estado === 'subiendo';

  const alElegir = (e: ChangeEvent<HTMLInputElement>) => {
    const f = e.target.files?.[0];
    e.target.value = '';
    if (f) onSubir(f);
  };

  return (
    <div className="flex flex-col gap-4 text-sm text-foreground">
      <ol className="m-0 flex list-none flex-col gap-2 p-0">
        {[
          `Descarga la plantilla: una carpeta por trámite seleccionado (${tramites.length}).`,
          'Pon cada archivo en su carpeta, con el nombre sugerido en faltantes.txt.',
          'Sube el zip completo.',
        ].map((texto, i) => (
          <li key={texto} className="flex items-start gap-2.5">
            <span
              aria-hidden="true"
              className="flex h-6 w-6 shrink-0 items-center justify-center rounded-full bg-secondary text-xs font-bold text-foreground"
            >
              {i + 1}
            </span>
            <span className="pt-0.5">{texto}</span>
          </li>
        ))}
      </ol>

      <pre
        tabIndex={0}
        role="group"
        aria-label="Estructura de la plantilla"
        className="max-h-48 overflow-x-auto overflow-y-auto rounded-lg border bg-secondary/40 p-3 font-mono text-xs leading-5 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
        style={{ borderColor: 'var(--di-border)' }}
      >
        {arbolPlantilla(tramites)}
      </pre>

      <div className="flex flex-col gap-2 sm:flex-row sm:flex-wrap sm:items-center">
        <button
          type="button"
          onClick={onDescargar}
          disabled={generando || subiendo}
          className={BOTON_SEC}
        >
          {generando ? (
            <>
              <span className="flit-cargador inline-flex" role="status" aria-label="Preparando la plantilla…">
                <Cargador className="!h-6 !w-6" />
              </span>
              Preparando la plantilla…
            </>
          ) : (
            <>
              <Icono nombre="nube-bajar" className="h-4 w-4" />
              Descargar plantilla
            </>
          )}
        </button>
        <button
          type="button"
          onClick={() => inputRef.current?.click()}
          disabled={subiendo || generando}
          aria-describedby={idAyuda}
          className={BOTON_PRI}
        >
          <Icono nombre="nube-subir" className="h-4 w-4" />
          {zip.estado === 'listo' ? 'Cambiar zip' : 'Subir zip'}
        </button>
        <input
          ref={inputRef}
          type="file"
          accept=".zip,application/zip,application/x-zip-compressed"
          className="sr-only"
          tabIndex={-1}
          aria-label="Elegir el zip de la plantilla"
          onChange={alElegir}
        />
      </div>

      {plantilla.estado === 'error' ? (
        <div className="flex flex-wrap items-center gap-3">
          <InlineAlert tone="error" compact>
            {plantilla.mensaje}
          </InlineAlert>
          <button type="button" onClick={onDescargar} className={BOTON_SEC}>
            Reintentar
          </button>
        </div>
      ) : null}

      {zip.estado === 'subiendo' ? (
        <div className="flex flex-col gap-2" aria-live="polite">
          <div className="flex items-center gap-2">
            <span className="flit-cargador inline-flex" role="status" aria-label={`Subiendo ${zip.nombre}…`}>
              <Cargador className="!h-6 !w-6" />
            </span>
            <span className="font-semibold">Subiendo {zip.nombre}…</span>
          </div>
          <BarraProgreso
            etiqueta={`Avance de la subida de ${zip.nombre}`}
            valor={Math.round(zip.progreso * 100)}
            maximo={100}
            textoValor={`${Math.round(zip.progreso * 100)} %`}
          />
        </div>
      ) : null}

      {zip.estado === 'listo' ? (
        <div className="flex flex-col gap-2">
          <div className="flex flex-wrap items-center gap-3" role="status">
            <Icono nombre="check" className="h-4 w-4 text-[color:var(--di-success,currentColor)]" />
            <span className="font-semibold">
              Zip cargado: {resumenZip(zip.zip.nombre, zip.zip.tamanoBytes)}
            </span>
            <button
              type="button"
              onClick={onQuitar}
              disabled={quitando}
              aria-busy={quitando}
              aria-label={`Quitar el zip ${zip.zip.nombre}`}
              className="inline-flex min-h-11! items-center gap-1 rounded-lg px-3 text-xs font-semibold hover:bg-secondary focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand disabled:cursor-wait disabled:opacity-60"
            >
              <Icono nombre="cerrar" className="h-3.5 w-3.5" />
              {quitando ? 'Quitando…' : 'Quitar zip'}
            </button>
          </div>
          {errorQuitar ? (
            <InlineAlert tone="error" compact>
              {errorQuitar}
            </InlineAlert>
          ) : null}
          {zip.zip.rechazados > 0 ? (
            <InlineAlert tone="warning" compact>
              {zip.zip.rechazados === 1
                ? '1 archivo del zip no se pudo leer y se dejó fuera.'
                : `${zip.zip.rechazados} archivos del zip no se pudieron leer y se dejaron fuera.`}
            </InlineAlert>
          ) : null}
        </div>
      ) : null}

      {zip.estado === 'error' && !zip.loteActivoId ? (
        <div>
          <InlineAlert tone="error" compact>
            {zip.mensaje}
          </InlineAlert>
        </div>
      ) : null}

      <p id={idAyuda} className="text-xs text-muted-foreground">
        Solo cuenta el ID de la carpeta (por ejemplo FT1-0000101); la placa es de ayuda. Si cambias
        el ID, el documento se asigna en la revisión. Zip de hasta {limiteMb} MB.
      </p>
    </div>
  );
}
