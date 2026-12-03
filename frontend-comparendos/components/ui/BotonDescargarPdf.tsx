"use client";

import { useEffect, useRef, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { Button } from "@flit/ui/Button";

const sinConexion = (objeto: string) => `No se pudo generar el PDF ${objeto}: no hay conexión con el servidor.`;
const generico = (objeto: string) => `No se pudo generar el PDF ${objeto}: fallo al armar el archivo.`;

/**
 * Feature B (oleada 3) — celda con el ancho y el alto del aviso YA reservados, para el botón con `aviso="izquierda"` en
 * una cabecera o un pie: botón + 18rem de aviso, 3 líneas de alto (en móvil el aviso va debajo y se reserva su alto).
 * Igual que en Trámites: que la celda parta línea depende del ancho de la pantalla, nunca de que aparezca el aviso.
 */
export const CELDA_BOTON_PDF_AL_LADO_CLS =
  "ml-auto flex min-h-10 min-w-0 max-w-full items-center justify-end max-sm:min-h-[5.75rem] max-sm:w-full max-sm:items-start sm:min-h-12 sm:w-[29.5rem]";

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
  objeto = "del seguimiento",
  aviso = "debajo",
}: {
  /** Pide el PDF y dispara la descarga; puede devolver el nombre del archivo para el aviso de éxito. */
  onDescargar: () => Promise<string | void>;
  etiqueta?: string;
  ariaLabel?: string;
  /** Qué se descarga, para «Generando PDF {objeto}…» y los errores sin texto del servidor. */
  objeto?: string;
  /** `debajo` del botón (por defecto) o a su `izquierda`, dentro de `CELDA_BOTON_PDF_AL_LADO_CLS` (en móvil, debajo). */
  aviso?: "debajo" | "izquierda";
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

  // Mientras genera, la espera es la del kit (`cargando` de @flit/ui/Button: gris, girador, aria-disabled sin soltar el
  // foco y clic ignorado), como en Trámites. Esta guarda cubre además el instante antes de que el estado se pinte (doble clic).
  const enCurso = useRef(false);
  const descargar = async () => {
    if (enCurso.current) return;
    enCurso.current = true;
    setEstado("generando");
    setMensaje(null);
    try {
      const nombre = await onDescargar();
      if (!vivo.current) return;
      setMensaje(typeof nombre === "string" && nombre ? `Descarga iniciada: ${nombre}` : "Descarga iniciada.");
      setEstado("ok");
    } catch (e: unknown) {
      if (!vivo.current) return;
      setMensaje(esErrorDeRed(e) ? sinConexion(objeto) : e instanceof Error && e.message ? e.message : generico(objeto));
      setEstado("error");
    } finally {
      enCurso.current = false;
    }
  };

  const generando = estado === "generando";
  const alLado = aviso === "izquierda";
  const anchoAviso = alLado ? "min-w-0 max-w-[18rem]" : "max-w-[20rem]";
  return (
    <div
      className={
        alLado
          ? "ml-auto flex min-w-0 max-w-full flex-row-reverse items-center gap-3 self-stretch max-sm:flex-col max-sm:items-end max-sm:gap-1.5"
          : "ml-auto flex min-w-0 max-w-full flex-col items-end gap-1.5"
      }
    >
      <Button variant="navy" size="sm" onClick={() => void descargar()} cargando={generando} aria-label={ariaLabel} className="shrink-0 rounded-full">
        {/* Con `cargando` el kit pone su girador delante del texto: sin la nube, para no mostrar dos íconos. */}
        {generando ? null : <Icono nombre="nube-bajar" className="h-3.5 w-3.5 shrink-0" />}
        {etiqueta}
      </Button>
      {generando ? (
        <div role="status" aria-live="polite" className={alLado ? "min-w-0 w-[12rem] max-w-full" : "w-full min-w-[12rem] max-w-[20rem]"}>
          <p className="text-right text-xs text-muted-foreground">Generando PDF {objeto}…</p>
          <div className="mt-1 h-1 w-full overflow-hidden rounded-full bg-muted">
            <div className="h-full w-1/3 animate-pulse rounded-full bg-flit-brand" />
          </div>
        </div>
      ) : null}
      {estado === "ok" && mensaje ? (
        // En móvil, un nombre de archivo muy largo partiría en más líneas de las reservadas: el aviso de éxito se recorta a 3
        // líneas en pantalla; el texto entero sigue en `title` y en la región viva.
        <p
          className={`${anchoAviso} break-words text-right text-xs max-sm:line-clamp-3`}
          style={{ color: "var(--flit-success-ink)" }}
          role="status"
          aria-live="polite"
          title={mensaje}
        >
          {mensaje}
        </p>
      ) : null}
      {estado === "error" && mensaje ? (
        <p className={`${anchoAviso} break-words text-right text-xs text-destructive`} role="alert">
          {mensaje}
        </p>
      ) : null}
    </div>
  );
}
