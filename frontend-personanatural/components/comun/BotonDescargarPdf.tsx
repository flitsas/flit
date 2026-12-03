"use client";

import { useEffect, useRef, useState } from "react";
import { Download, LoaderCircle } from "lucide-react";
import { boton } from "@/components/landing/estilos";
import { mensajeDe } from "@/lib/api/errores";

/**
 * Feature B (oleada 5) — botón «Descargar PDF» del portal ciudadano. Mismo comportamiento que el de Trámites
 * (`frontend/components/atom/BotonDescargarPdf.tsx`): «Generando…» mientras el servidor arma el archivo, «Descarga
 * iniciada: {archivo}» y, si falla, el error en `role="alert"`; un fallo nunca se presenta como éxito; guarda contra el
 * doble clic. Con el aspecto de este portal (sin @flit/ui) y con sus textos de error por código (`mensajeDe`): el portal
 * público nunca muestra el texto crudo del servidor.
 */

/**
 * Celda con el ancho y el alto del aviso ya reservados (botón + aviso al lado; en móvil, debajo). En móvil: botón de 40 px
 * (h-10, más alto que el del kit) + 6 px + 3 líneas de 16 px = 94 px → 6rem.
 */
export const CELDA_BOTON_PDF_CLS =
  "ml-auto flex min-h-10 min-w-0 max-w-full items-center justify-end max-sm:min-h-[6rem] max-sm:w-full max-sm:items-start sm:min-h-12 sm:w-[29.5rem]";

function esErrorDeRed(e: unknown): boolean {
  return e instanceof TypeError && /failed to fetch|load failed|networkerror/i.test(e.message);
}

export function BotonDescargarPdf({
  onDescargar,
  onError,
  deshabilitado = false,
  ariaLabel,
  objeto,
}: {
  /** Pide el PDF y dispara la descarga; devuelve el nombre del archivo para el aviso de éxito. */
  onDescargar: () => Promise<string | void>;
  /** Para compartir el bloqueo por intentos con la consulta (un 429 arranca la misma espera). */
  onError?: (e: unknown) => void;
  /** Mientras la consulta está bloqueada por intentos, el botón tampoco pide nada. */
  deshabilitado?: boolean;
  ariaLabel?: string;
  /** «del seguimiento»… para «Generando PDF {objeto}…». */
  objeto: string;
}) {
  const [estado, setEstado] = useState<"idle" | "generando" | "ok" | "error">("idle");
  const [mensaje, setMensaje] = useState<string | null>(null);
  const vivo = useRef(true);
  const enCurso = useRef(false);
  useEffect(() => {
    vivo.current = true;
    return () => {
      vivo.current = false;
    };
  }, []);

  const descargar = async () => {
    if (enCurso.current || deshabilitado) return;
    enCurso.current = true;
    setEstado("generando");
    setMensaje(null);
    try {
      const nombre = await onDescargar();
      if (!vivo.current) return;
      setMensaje(typeof nombre === "string" && nombre ? `Descarga iniciada: ${nombre}` : "Descarga iniciada.");
      setEstado("ok");
    } catch (e: unknown) {
      onError?.(e);
      if (!vivo.current) return;
      setMensaje(esErrorDeRed(e) ? `No se pudo generar el PDF ${objeto}: no hay conexión.` : mensajeDe(e));
      setEstado("error");
    } finally {
      enCurso.current = false;
    }
  };

  const generando = estado === "generando";
  const aviso = "min-w-0 max-w-[18rem] break-words text-right text-xs max-sm:line-clamp-3";
  return (
    <div className="ml-auto flex min-w-0 max-w-full flex-row-reverse items-center gap-3 self-stretch max-sm:flex-col max-sm:items-end max-sm:gap-1.5">
      <button
        type="button"
        onClick={() => void descargar()}
        disabled={deshabilitado}
        aria-disabled={generando || undefined}
        aria-busy={generando || undefined}
        aria-label={ariaLabel}
        className={boton("back", "h-10 shrink-0 px-5", "none")}
      >
        {generando ? <LoaderCircle className="animate-spin" aria-hidden /> : <Download aria-hidden />}
        Descargar PDF
      </button>
      {generando ? (
        <p role="status" aria-live="polite" className={`${aviso} text-foreground/70`}>
          Generando PDF {objeto}…
        </p>
      ) : null}
      {estado === "ok" && mensaje ? (
        <p role="status" aria-live="polite" className={`${aviso} text-success`} title={mensaje}>
          {mensaje}
        </p>
      ) : null}
      {estado === "error" && mensaje ? (
        <p role="alert" className={`${aviso} text-alert`}>
          {mensaje}
        </p>
      ) : null}
    </div>
  );
}
