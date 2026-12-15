'use client';

import { useId, useRef, useState, type DragEvent } from 'react';
import { Icono } from '@flit/ui/Icono';
import { formatearTamano } from '@/lib/tramites/carga-documentos/archivos';
import { textoArchivosContador } from '@/lib/tramites/carga-documentos/licencias';
import { TEXTO_ELIGE_ARCHIVOS, TEXTO_SUELTALOS } from './ZonaSueltaTramite';

/**
 * Épica #14676 · HU #15067 — la ÚNICA zona de soltado de la carga de licencias (no hay zona por trámite ni zip: las
 * licencias se asignan solas por el nombre o por lo que se lee en el documento). Mismo estilo que la zona por fila:
 * borde punteado, chips con «Quitar», errores por archivo con `role="alert"` y botón «elige archivos» operable con teclado.
 * El `<input>` siempre está montado.
 */
export interface ZonaSueltaLicenciasProps {
  archivos: readonly File[];
  errores: readonly string[];
  deshabilitada?: boolean;
  onAgregar: (archivos: File[]) => void;
  onQuitar: (indice: number) => void;
}

const FOCO = 'focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand';
const BOTON_TERCIARIO = `inline-flex items-center gap-1.5 rounded-lg px-2 text-xs font-semibold text-flit-brand-ink hover:bg-secondary ${FOCO} min-h-11!`;

function ErrorArchivo({ texto }: { texto: string }) {
  const corte = texto.indexOf(': ');
  if (corte <= 0) return <span>{texto}</span>;
  return (
    <span>
      <strong className="font-bold">{texto.slice(0, corte)}</strong>
      {texto.slice(corte)}
    </span>
  );
}

export function ZonaSueltaLicencias({ archivos, errores, deshabilitada = false, onAgregar, onQuitar }: ZonaSueltaLicenciasProps) {
  const inputRef = useRef<HTMLInputElement>(null);
  const idErrores = useId();
  const [encima, setEncima] = useState(false);
  const hay = archivos.length > 0;
  const descripcion = errores.length > 0 ? idErrores : undefined;

  const alSoltar = (e: DragEvent<HTMLDivElement>) => {
    e.preventDefault();
    setEncima(false);
    if (deshabilitada) return;
    const soltados = Array.from(e.dataTransfer?.files ?? []);
    if (soltados.length > 0) onAgregar(soltados);
  };
  const elegir = () => inputRef.current?.click();

  return (
    <div className="flex flex-col gap-1.5">
      <div
        role="group"
        aria-label="Licencias de la carga"
        onDragOver={(e) => {
          e.preventDefault();
          setEncima(true);
        }}
        onDragLeave={() => setEncima(false)}
        onDrop={alSoltar}
        data-testid="zona-licencias"
        className={`flex flex-col gap-2 rounded-lg border border-dashed px-4 py-4 transition ${
          encima ? 'border-flit-brand bg-flit-brand/5' : 'border-[var(--border-strong)]'
        }`}
      >
        {hay ? (
          <>
            {archivos.length > 3 ? (
              <p className="m-0 text-xs text-[color:var(--di-text-secondary)]" data-testid="contador-archivos">
                {textoArchivosContador(archivos.length)}
              </p>
            ) : null}
            <ul className="m-0 flex list-none flex-wrap items-center gap-1.5 p-0">
              {archivos.map((f, i) => (
                <li
                  key={`${f.name}-${f.size}-${i}`}
                  title={`${f.name} · ${formatearTamano(f.size)}`}
                  className="inline-flex max-w-full items-center gap-1 rounded-full bg-secondary py-0.5 pl-2.5 pr-1 text-xs text-foreground"
                >
                  <Icono nombre="archivo" className="h-3 w-3 shrink-0" />
                  <span className="max-w-[14rem] truncate">{f.name}</span>
                  <button
                    type="button"
                    aria-label={`Quitar ${f.name}`}
                    disabled={deshabilitada}
                    onClick={() => onQuitar(i)}
                    className={`inline-flex h-7 w-7 shrink-0 items-center justify-center rounded-full hover:bg-card ${FOCO} disabled:cursor-not-allowed disabled:opacity-60 max-lg:min-h-11! max-lg:min-w-11!`}
                  >
                    <Icono nombre="cerrar" className="h-3.5 w-3.5" />
                  </button>
                </li>
              ))}
              <li>
                <button type="button" disabled={deshabilitada} onClick={elegir} aria-describedby={descripcion} className={BOTON_TERCIARIO}>
                  <Icono nombre="mas" className="h-3.5 w-3.5" />
                  Añadir
                </button>
              </li>
            </ul>
          </>
        ) : (
          <button
            type="button"
            disabled={deshabilitada}
            onClick={elegir}
            aria-describedby={descripcion}
            className={`inline-flex w-full items-center justify-center gap-2 rounded-md px-1 text-sm text-[color:var(--di-text-secondary)] hover:bg-secondary ${FOCO} min-h-11! disabled:cursor-not-allowed disabled:opacity-60`}
          >
            <Icono nombre="nube-subir" className="h-5 w-5 shrink-0" />
            <span>{encima ? TEXTO_SUELTALOS : 'Suelta aquí o'}</span>
            {encima ? null : <span className="font-semibold text-flit-brand-ink underline underline-offset-2">{TEXTO_ELIGE_ARCHIVOS}</span>}
          </button>
        )}
      </div>

      <input
        ref={inputRef}
        type="file"
        multiple
        accept=".pdf,application/pdf"
        tabIndex={-1}
        aria-hidden="true"
        className="hidden"
        data-testid="input-licencias"
        onChange={(e) => {
          const elegidos = Array.from(e.target.files ?? []);
          e.target.value = '';
          if (elegidos.length > 0) onAgregar(elegidos);
        }}
      />

      {errores.length > 0 ? (
        <ul id={idErrores} role="alert" className="m-0 flex list-none flex-col gap-0.5 p-0 text-xs font-semibold text-destructive">
          {errores.map((e) => (
            <li key={e} className="flex items-start gap-1">
              <Icono nombre="alerta" className="mt-0.5 h-3.5 w-3.5 shrink-0" />
              <ErrorArchivo texto={e} />
            </li>
          ))}
        </ul>
      ) : null}
    </div>
  );
}
