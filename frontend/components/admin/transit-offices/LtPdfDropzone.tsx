"use client";

import { useId, useRef, useState } from "react";
import { Icono } from "@flit/ui/Icono";

/** HU #14948 — la Licencia de Tránsito del organismo es SOLO PDF (el backend responde `invalid_mime`). */
export function esPdf(file: File): boolean {
  return file.type === "application/pdf" || /\.pdf$/i.test(file.name);
}

interface Props {
  /** PDF ya listo (o `null`). El estado vive en el padre, que también lo manda a analizar (OCR). */
  file: File | null;
  /** Recibe SOLO un PDF válido, o `null` al quitar. Un no-PDF nunca llega aquí. */
  onFile: (file: File | null) => void;
  disabled?: boolean;
  /** Nombre accesible del selector de archivo (se conserva el de cada modal). */
  ariaLabel: string;
}

/**
 * Zona para arrastrar el PDF de la Licencia de Tránsito. Borde punteado y tokens del kit, igual que
 * `BatchDropzone`. También se elige con teclado: el `<input type="file">` queda dentro de la zona y
 * recibe el foco (Enter/Espacio abren el selector).
 *
 * Estados: vacía · arrastrando encima · lista (con «Quitar») · error. Un no-PDF NO reemplaza al PDF
 * que ya está listo: solo muestra el error.
 */
export function LtPdfDropzone({ file, onFile, disabled = false, ariaLabel }: Props) {
  const inputId = useId();
  const errorId = useId();
  const inputRef = useRef<HTMLInputElement>(null);
  const [dragging, setDragging] = useState(false);
  const [error, setError] = useState(false);
  const depth = useRef(0);

  const recibir = (f: File | undefined) => {
    if (!f || disabled) return;
    if (!esPdf(f)) {
      setError(true);
      return;
    }
    setError(false);
    onFile(f);
  };

  const quitar = () => {
    setError(false);
    if (inputRef.current) inputRef.current.value = "";
    onFile(null);
  };

  // Con un PDF ya listo, el error no tiñe la zona (el PDF sigue vigente): se dice debajo.
  const tono = error && !file
    ? { borde: "var(--badge-danger-border)", fondo: "var(--badge-danger-bg)" }
    : dragging
      ? { borde: "var(--color-flit-brand)", fondo: "var(--badge-info-bg)" }
      : file
        ? { borde: "var(--badge-success-border)", fondo: "var(--badge-success-bg)" }
        : { borde: "var(--border)", fondo: undefined };

  return (
    <div data-testid="lt-dropzone">
      <div
        onDragOver={(e) => e.preventDefault()}
        onDragEnter={(e) => {
          e.preventDefault();
          depth.current += 1;
          if (!disabled) setDragging(true);
        }}
        onDragLeave={(e) => {
          e.preventDefault();
          depth.current = Math.max(0, depth.current - 1);
          if (depth.current === 0) setDragging(false);
        }}
        onDrop={(e) => {
          e.preventDefault();
          depth.current = 0;
          setDragging(false);
          recibir(e.dataTransfer?.files?.[0]);
        }}
        className="relative rounded-xl border-2 border-dashed bg-card px-4 py-5 text-center transition-all duration-200 focus-within:ring-2 focus-within:ring-flit-brand focus-within:ring-offset-2"
        style={{ borderColor: tono.borde, background: tono.fondo, opacity: disabled ? 0.6 : 1 }}
      >
        {file ? (
          <div className="flex items-center justify-between gap-3 text-left">
            <div className="flex min-w-0 items-center gap-2">
              <Icono nombre="check" className="h-4 w-4 shrink-0" style={{ color: "var(--badge-success-fg)" }} />
              <div className="min-w-0">
                <p className="truncate text-xs font-semibold" data-testid="lt-dropzone-nombre">
                  {file.name}
                </p>
                <p className="text-[11px] opacity-70">PDF listo para adjuntar al aprobar</p>
              </div>
            </div>
          </div>
        ) : (
          <label htmlFor={inputId} className="block cursor-pointer">
            <Icono
              nombre={error ? "alerta" : "archivo-subir"}
              className="mx-auto h-5 w-5"
              style={{ color: error ? "var(--badge-danger-fg)" : undefined }}
            />
            {error ? (
              <>
                <span className="mt-1 block text-xs font-semibold" style={{ color: "var(--badge-danger-fg)" }}>
                  Este archivo no es un PDF.
                </span>
                <span className="block text-[11px] opacity-70">La zona solo acepta PDF.</span>
              </>
            ) : dragging ? (
              <span className="mt-1 block text-xs font-semibold">Suelta el PDF aquí</span>
            ) : (
              <>
                <span className="mt-1 block text-xs font-semibold">Arrastra el PDF de la licencia de tránsito</span>
                <span className="block text-[11px] opacity-70">o elige un archivo · Solo PDF</span>
              </>
            )}
          </label>
        )}
        {/* El input siempre está montado y es accesible por teclado; visualmente lo cubre la zona. */}
        <input
          ref={inputRef}
          id={inputId}
          type="file"
          accept="application/pdf,.pdf"
          aria-label={ariaLabel}
          aria-describedby={error ? errorId : undefined}
          disabled={disabled}
          className="sr-only"
          onChange={(e) => {
            const f = e.target.files?.[0];
            e.target.value = "";
            recibir(f);
          }}
        />
      </div>
      {error && file ? (
        <p id={errorId} role="alert" className="mt-2 text-[11px] font-semibold" style={{ color: "var(--badge-danger-fg)" }}>
          Este archivo no es un PDF. La zona solo acepta PDF.
        </p>
      ) : error ? (
        <p id={errorId} role="alert" className="sr-only">
          Este archivo no es un PDF. La zona solo acepta PDF.
        </p>
      ) : null}
      {file ? (
        <div className="mt-2 flex items-center gap-3">
          <button
            type="button"
            onClick={quitar}
            disabled={disabled}
            className="text-xs font-semibold underline underline-offset-2 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-2 disabled:opacity-50"
          >
            Quitar
          </button>
          <button
            type="button"
            onClick={() => inputRef.current?.click()}
            disabled={disabled}
            className="text-xs underline underline-offset-2 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-2 disabled:opacity-50"
          >
            Cambiar archivo
          </button>
        </div>
      ) : null}
    </div>
  );
}
