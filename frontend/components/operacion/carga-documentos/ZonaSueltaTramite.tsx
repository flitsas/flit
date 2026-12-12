'use client';

import { useId, useRef, useState, type DragEvent } from 'react';
import { Icono } from '@flit/ui/Icono';
import { ACCEPT_ARCHIVOS, formatearTamano } from '@/lib/tramites/carga-documentos/archivos';

/**
 * Épica #14676 · HU 5.2 — zona de suelta de UNA fila (un trámite). Se puede soltar o elegir con el
 * botón «Elegir archivos» (operable con teclado). Los archivos quedan atados a la fila y se listan con
 * «Quitar». Los errores por archivo salen en una línea con `role="alert"` y no frenan al resto.
 */
export interface ZonaSueltaTramiteProps {
  /** ID visible del trámite, para los nombres accesibles. */
  tramiteId: string;
  archivos: readonly File[];
  errores: readonly string[];
  /** `true` si el trámite no tiene faltantes: la zona sirve solo para reemplazos. */
  soloReemplazo?: boolean;
  onAgregar: (archivos: File[]) => void;
  onQuitar: (indice: number) => void;
}

const BOTON_SEC =
  'inline-flex items-center gap-1.5 rounded-lg border border-[var(--border-strong)] px-3 py-1.5 text-xs font-semibold text-foreground transition hover:bg-secondary focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand max-lg:min-h-11!';

export function ZonaSueltaTramite({
  tramiteId,
  archivos,
  errores,
  soloReemplazo = false,
  onAgregar,
  onQuitar,
}: ZonaSueltaTramiteProps) {
  const inputRef = useRef<HTMLInputElement>(null);
  const idErrores = useId();
  const [encima, setEncima] = useState(false);
  const hay = archivos.length > 0;

  const alSoltar = (e: DragEvent<HTMLDivElement>) => {
    e.preventDefault();
    setEncima(false);
    const soltados = Array.from(e.dataTransfer?.files ?? []);
    if (soltados.length > 0) onAgregar(soltados);
  };

  return (
    <div className="flex flex-col gap-2">
      <div
        role="group"
        aria-label={`Documentos del trámite ${tramiteId}`}
        onDragOver={(e) => {
          e.preventDefault();
          setEncima(true);
        }}
        onDragLeave={() => setEncima(false)}
        onDrop={alSoltar}
        className={`flex flex-col gap-2 rounded-lg border border-dashed p-3 transition ${
          encima ? 'border-flit-brand bg-flit-brand/5' : 'border-[var(--border-strong)]'
        }`}
      >
        {hay ? (
          <ul className="flex flex-col gap-1.5">
            {archivos.map((f, i) => (
              <li
                key={`${f.name}-${f.size}-${i}`}
                className="flex items-center justify-between gap-2 rounded-md bg-secondary px-2 py-1"
              >
                <span className="min-w-0 truncate text-foreground" title={f.name}>
                  {f.name} <span className="text-muted-foreground">· {formatearTamano(f.size)}</span>
                </span>
                <button
                  type="button"
                  aria-label={`Quitar ${f.name}`}
                  onClick={() => onQuitar(i)}
                  className="inline-flex shrink-0 items-center gap-1 rounded-md px-2 py-1 text-xs font-semibold text-foreground hover:bg-card focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand max-lg:min-h-11!"
                >
                  <Icono nombre="cerrar" className="h-3.5 w-3.5" />
                  Quitar
                </button>
              </li>
            ))}
          </ul>
        ) : (
          <p className="text-muted-foreground">
            {soloReemplazo
              ? 'Suelta aquí un archivo solo si quieres reemplazar uno de los que ya tiene.'
              : 'Suelta aquí los documentos de este trámite'}
          </p>
        )}
        <div>
          <button
            type="button"
            onClick={() => inputRef.current?.click()}
            aria-label={`${hay ? 'Añadir más' : 'Elegir archivos'} para el trámite ${tramiteId}`}
            aria-describedby={errores.length > 0 ? idErrores : undefined}
            className={BOTON_SEC}
          >
            <Icono nombre="nube-subir" className="h-3.5 w-3.5" />
            {hay ? 'Añadir más' : 'Elegir archivos'}
          </button>
          <input
            ref={inputRef}
            type="file"
            multiple
            accept={ACCEPT_ARCHIVOS}
            tabIndex={-1}
            aria-hidden="true"
            className="hidden"
            data-testid={`input-archivos-${tramiteId}`}
            onChange={(e) => {
              const elegidos = Array.from(e.target.files ?? []);
              e.target.value = '';
              if (elegidos.length > 0) onAgregar(elegidos);
            }}
          />
        </div>
      </div>
      {errores.length > 0 ? (
        <ul id={idErrores} role="alert" className="flex flex-col gap-0.5 text-xs font-semibold text-destructive">
          {errores.map((e) => (
            <li key={e}>{e}</li>
          ))}
        </ul>
      ) : null}
    </div>
  );
}
