"use client";

import { useEffect, useRef, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { Button } from "@flit/ui/Button";

const MENSAJE_SIN_CONEXION = "No se pudo generar el PDF del seguimiento: no hay conexión con el servidor.";
const MENSAJE_GENERICO = "No se pudo generar el PDF del seguimiento: fallo al armar el archivo.";

/**
 * Corte de red de `fetch`: TypeError con el texto del navegador (Chrome «Failed to fetch», Safari «Load failed»,
 * Firefox «NetworkError…»). Un TypeError de programación (`undefined.x`) NO es un corte: no se disfraza.
 */
function esErrorDeRed(e: unknown): boolean {
  return e instanceof TypeError && /failed to fetch|load failed|networkerror/i.test(e.message);
}

/**
 * Botón «Descargar PDF» del seguimiento del comparendo. Estados: «Generando PDF del seguimiento…» mientras el servidor
 * arma el archivo, «Descarga iniciada: {archivo}» y, si falla, el texto del servidor tal cual (ya viene redactado para
 * quien lo lee) en `role="alert"`; un fallo nunca se presenta como éxito. Copia adaptada de
 * `frontend/components/atom/BotonDescargarPdf.tsx` (Trámites).
 */
export function BotonDescargarPdf({
  onDescargar,
  etiqueta = "Descargar PDF",
  ariaLabel,
}: {
  /** Pide el PDF y dispara la descarga; puede devolver el nombre del archivo para el aviso de éxito. */
  onDescargar: () => Promise<string | void>;
  etiqueta?: string;
  ariaLabel?: string;
}) {
  const [estado, setEstado] = useState<"idle" | "generando" | "ok" | "error">("idle");
  const [mensaje, setMensaje] = useState<string | null>(null);
  const vivo = useRef(true);
  useEffect(() => {
    vivo.current = true;
    return () => {
      vivo.current = false;
    };
  }, []);

  const descargar = async () => {
    setEstado("generando");
    setMensaje(null);
    try {
      const nombre = await onDescargar();
      if (!vivo.current) return;
      setMensaje(typeof nombre === "string" && nombre ? `Descarga iniciada: ${nombre}` : "Descarga iniciada.");
      setEstado("ok");
    } catch (e: unknown) {
      if (!vivo.current) return;
      setMensaje(esErrorDeRed(e) ? MENSAJE_SIN_CONEXION : e instanceof Error && e.message ? e.message : MENSAJE_GENERICO);
      setEstado("error");
    }
  };

  const generando = estado === "generando";
  return (
    <div className="ml-auto flex min-w-0 max-w-full flex-col items-end gap-1.5">
      <Button variant="navy" size="sm" onClick={() => void descargar()} disabled={generando} aria-busy={generando} aria-label={ariaLabel} className="rounded-full">
        <Icono nombre="nube-bajar" className="h-3.5 w-3.5 shrink-0" />
        {etiqueta}
      </Button>
      {generando ? (
        <div role="status" aria-live="polite" className="w-full min-w-[12rem] max-w-[20rem]">
          <p className="text-right text-xs text-muted-foreground">Generando PDF del seguimiento…</p>
          <div className="mt-1 h-1 w-full overflow-hidden rounded-full bg-muted">
            <div className="h-full w-1/3 animate-pulse rounded-full bg-flit-brand" />
          </div>
        </div>
      ) : null}
      {estado === "ok" && mensaje ? (
        <p className="max-w-[20rem] break-words text-right text-xs" style={{ color: "var(--flit-success-ink)" }} role="status" aria-live="polite">
          {mensaje}
        </p>
      ) : null}
      {estado === "error" && mensaje ? (
        <p className="max-w-[20rem] break-words text-right text-xs text-destructive" role="alert">
          {mensaje}
        </p>
      ) : null}
    </div>
  );
}
