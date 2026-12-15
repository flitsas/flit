'use client';

import { useId, useRef, useState, type DragEvent } from 'react';
import { Icono } from '@flit/ui/Icono';
import { ACCEPT_ARCHIVOS, formatearTamano } from '@/lib/tramites/carga-documentos/archivos';

/**
 * Épica #14676 · HU 5.2 — zona de suelta de UNA fila (un trámite), compacta: una línea «Suelta aquí o elige
 * archivos». Se puede soltar o elegir con el botón (operable con teclado). Los archivos quedan atados a la
 * fila como chips con su botón-icono «Quitar {archivo}». Los errores por archivo salen debajo con
 * `role="alert"` y no frenan al resto.
 *
 * Trámite completo (`soloReemplazo`): no hay caja; solo «Reemplazar un documento», que abre la zona. Si ya
 * hay archivos añadidos, la zona se muestra abierta. El `<input>` siempre está montado.
 */
export interface ZonaSueltaTramiteProps {
  /** ID visible del trámite, para los nombres accesibles. */
  tramiteId: string;
  archivos: readonly File[];
  errores: readonly string[];
  /** `true` si el trámite está completo: la zona sirve solo para reemplazos y arranca plegada. */
  soloReemplazo?: boolean;
  onAgregar: (archivos: File[]) => void;
  onQuitar: (indice: number) => void;
}

export const TEXTO_SUELTA_O = 'Suelta o';
export const TEXTO_ELIGE_ARCHIVOS = 'elige archivos';
export const TEXTO_SUELTALOS = 'Suéltalos aquí';
export const TEXTO_REEMPLAZAR_UN_DOCUMENTO = 'Reemplazar un documento';
export const TEXTO_AYUDA_REEMPLAZO = 'Solo si quieres reemplazar uno que ya tiene.';

const FOCO = 'focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand';
const BOTON_TEXTO = `inline-flex items-center gap-1 rounded-md px-1 font-semibold text-flit-brand-ink underline underline-offset-2 hover:bg-secondary ${FOCO} min-h-11!`;
const BOTON_TERCIARIO = `inline-flex items-center gap-1.5 rounded-lg px-2 text-xs font-semibold text-flit-brand-ink hover:bg-secondary ${FOCO} min-h-11!`;

/** «{archivo}: motivo» → el nombre del archivo va en negrita. */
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
  const idZona = useId();
  const [encima, setEncima] = useState(false);
  const [desplegada, setDesplegada] = useState(false);
  const hay = archivos.length > 0;
  // Un trámite completo oculta la zona tras «Reemplazar un documento»; lo que el usuario ya puso no se oculta.
  const visible = !soloReemplazo || desplegada || hay;

  const alSoltar = (e: DragEvent<HTMLDivElement>) => {
    e.preventDefault();
    setEncima(false);
    const soltados = Array.from(e.dataTransfer?.files ?? []);
    if (soltados.length > 0) onAgregar(soltados);
  };

  const elegir = () => inputRef.current?.click();
  const descripcion = errores.length > 0 ? idErrores : undefined;

  return (
    <div className="flex flex-col gap-1.5">
      {soloReemplazo && !hay ? (
        <button
          type="button"
          aria-expanded={desplegada}
          aria-controls={idZona}
          onClick={() => setDesplegada((v) => !v)}
          className={`${BOTON_TERCIARIO} self-start`}
        >
          <Icono nombre="nube-subir" className="h-3.5 w-3.5" />
          {TEXTO_REEMPLAZAR_UN_DOCUMENTO}
        </button>
      ) : null}

      <div id={idZona} hidden={!visible} className={`${visible ? 'flex' : 'hidden'} flex-col gap-1.5`}>
        {soloReemplazo && !hay ? (
          <p className="text-xs text-[color:var(--di-text-secondary)]">{TEXTO_AYUDA_REEMPLAZO}</p>
        ) : null}
        <div
          role="group"
          aria-label={`Documentos del trámite ${tramiteId}`}
          onDragOver={(e) => {
            e.preventDefault();
            setEncima(true);
          }}
          onDragLeave={() => setEncima(false)}
          onDrop={alSoltar}
          className={`flex flex-col gap-1.5 rounded-lg border border-dashed px-3 py-2 transition ${
            encima ? 'border-flit-brand bg-flit-brand/5' : 'border-[var(--border-strong)]'
          }`}
        >
          {hay ? (
            <>
              {archivos.length > 3 ? (
                <p className="text-xs text-[color:var(--di-text-secondary)]">{archivos.length} archivos</p>
              ) : null}
              <ul className="m-0 flex list-none flex-wrap items-center gap-1.5 p-0">
                {archivos.map((f, i) => (
                  <li
                    key={`${f.name}-${f.size}-${i}`}
                    title={`${f.name} · ${formatearTamano(f.size)}`}
                    className="inline-flex max-w-full items-center gap-1 rounded-full bg-secondary py-0.5 pl-2.5 pr-1 text-xs text-foreground"
                  >
                    <Icono nombre="archivo" className="h-3 w-3 shrink-0" />
                    <span className="max-w-[12rem] truncate">{f.name}</span>
                    <button
                      type="button"
                      aria-label={`Quitar ${f.name}`}
                      onClick={() => onQuitar(i)}
                      className={`inline-flex h-7 w-7 shrink-0 items-center justify-center rounded-full hover:bg-card ${FOCO} max-lg:min-h-11! max-lg:min-w-11!`}
                    >
                      <Icono nombre="cerrar" className="h-3.5 w-3.5" />
                    </button>
                  </li>
                ))}
                <li>
                  <button
                    type="button"
                    onClick={elegir}
                    aria-label={`Añadir más para el trámite ${tramiteId}`}
                    aria-describedby={descripcion}
                    className={`${BOTON_TERCIARIO} px-2`}
                  >
                    <Icono nombre="mas" className="h-3.5 w-3.5" />
                    Añadir
                  </button>
                </li>
              </ul>
            </>
          ) : (
            <button
              type="button"
              onClick={elegir}
              aria-label={`Elegir archivos para el trámite ${tramiteId}`}
              aria-describedby={descripcion}
              className={`inline-flex w-full items-center justify-center gap-1.5 whitespace-nowrap rounded-md px-1 text-xs text-[color:var(--di-text-secondary)] hover:bg-secondary ${FOCO} min-h-9! max-lg:min-h-11!`}
            >
              <Icono nombre="nube-subir" className="h-4 w-4 shrink-0" />
              <span>{encima ? TEXTO_SUELTALOS : TEXTO_SUELTA_O}</span>
              {encima ? null : (
                <span className="font-semibold text-flit-brand-ink underline underline-offset-2">{TEXTO_ELIGE_ARCHIVOS}</span>
              )}
            </button>
          )}
        </div>
      </div>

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

      {errores.length > 0 ? (
        <ul
          id={idErrores}
          role="alert"
          className="m-0 flex list-none flex-col gap-0.5 p-0 text-xs font-semibold text-destructive"
        >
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
