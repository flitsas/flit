"use client";

import { useEffect, useRef, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { IconoDxDescargarZip } from "@/components/dx/iconos/IconoDxDescargarZip";
import { BOTON_PRIMARIO_CLS, BOTON_REINTENTAR_CLS, BOTON_SECUNDARIO_CLS } from "@/components/configuracion/estilos";
import { DialogoColumnasExcel, type ResultadoDescargaExcel } from "@/components/reportes/DialogoColumnasExcel";
import { ApiError } from "@/lib/api";
import type { EstadoDiagnostico } from "@/lib/diagnosticos/api";
import { INTERVALO_SONDEO_ZIP_MS, estadoZip, mensajeDescarga, pedirZip, urlArchivoZip, type EstadoEvidencia } from "@/lib/reportes/api";
import { guardarPreferenciaColumnas } from "@/lib/reportes/columnasExcel";
import type { ColumnasGrilla } from "@/lib/tablero/api";
import { useDescarga } from "@/lib/reportes/useDescarga";
import { pedirSondeoNotificaciones } from "@/lib/notificaciones/useNotificaciones";

export const MENSAJE_ZIP_ERROR = "No se pudo generar el ZIP; vuelve a pedirlo";

type Zip =
  | { fase: "inactivo" }
  | { fase: "pidiendo" }
  | { fase: "preparando"; ev: EstadoEvidencia }
  | { fase: "lista"; ev: EstadoEvidencia }
  | { fase: "error"; mensaje: string; reintentable: boolean };

export interface DescargasLoteProps {
  diagnosticoId: string;
  estadoLote: EstadoDiagnostico;
  /** Capacidad `descargarReportes` de la sesión: sin ella no se pinta nada (la API vuelve a exigir el permiso). */
  puedeDescargar: boolean;
  /** `grilla.columnas` del lote: el selector de columnas del Excel solo muestra las fuentes que consulta (HU #14814). */
  columnasGrilla: ColumnasGrilla;
}

const pendientesTexto = (n: number) => (n <= 0 ? "" : n === 1 ? " 1 vehículo sin terminar no se incluye." : ` ${n} vehículos sin terminar no se incluyen.`);

function textoEstado(zip: Zip): string {
  if (zip.fase === "pidiendo") return "Pidiendo el ZIP…";
  if (zip.fase === "preparando") return `Preparando ${zip.ev.vehiculos_incluidos} PDF…${pendientesTexto(zip.ev.vehiculos_pendientes)}`;
  if (zip.fase === "lista") return `El ZIP está listo: ${zip.ev.vehiculos_incluidos} PDF.${pendientesTexto(zip.ev.vehiculos_pendientes)}`;
  return "";
}

/** Siguiente fase según el estado que devolvió la API. */
function faseDe(ev: EstadoEvidencia): Zip {
  if (ev.estado === "LISTA") return { fase: "lista", ev };
  if (ev.estado === "ERROR") return { fase: "error", mensaje: MENSAJE_ZIP_ERROR, reintentable: true };
  return { fase: "preparando", ev };
}

/**
 * Barra de descargas del lote, en la misma sección que «Seleccionar todos los elegibles» (HU #13851, F07-C7/C11/C13): «Excel del lote» (HU #14814: abre el selector de
 * columnas, que guarda la preferencia y baja el Excel; si no se guardó, aquí queda el aviso con «Guardar de nuevo») y
 * «PDF de todos (ZIP)», que pide el ZIP en segundo plano (Q2), anuncia «Preparando N PDF…» en una región aria-live y
 * sondea el estado cada 3 s hasta LISTA (enlace del .zip) o ERROR (aviso con Reintentar). El sondeo termina en LISTA, en
 * ERROR, si falla la lectura y al desmontar. El 409 SIN_VEHICULOS_TERMINADOS se explica sin enlace.
 */
export function DescargasLote({ diagnosticoId, estadoLote, puedeDescargar, columnasGrilla }: DescargasLoteProps) {
  const [zip, setZip] = useState<Zip>({ fase: "inactivo" });
  const [selectorAbierto, setSelectorAbierto] = useState(false);
  const [errorExcel, setErrorExcel] = useState<string | null>(null);
  // Selección que el PUT no guardó: «Guardar de nuevo» la reenvía tal cual.
  const [noGuardada, setNoGuardada] = useState<string[] | null>(null);
  const [guardando, setGuardando] = useState(false);
  // «Guardar de nuevo» volvió a fallar: el aviso pasa a error. Cuenta los fallos para volver a montar la alerta en cada uno
  // (así el lector de pantalla la anuncia otra vez).
  const [fallosGuardado, setFallosGuardado] = useState(0);
  const archivoZip = useDescarga(`diagnostico-${diagnosticoId.slice(0, 8)}.zip`);
  const montado = useRef(true);
  useEffect(() => {
    montado.current = true;
    return () => {
      montado.current = false;
    };
  }, []);

  const enCurso = zip.fase === "preparando" ? zip.ev : null;
  useEffect(() => {
    if (!enCurso) return;
    const control = new AbortController();
    const temporizador = setTimeout(() => {
      estadoZip(diagnosticoId, enCurso.id, control.signal)
        .then((ev) => {
          if (control.signal.aborted) return;
          const siguiente = faseDe(ev);
          setZip(siguiente);
          // HU #14562 AC51/AC52: el ZIP terminó; la campana sondea ya para mostrar su aviso persistente.
          if (siguiente.fase === "lista") pedirSondeoNotificaciones();
        })
        .catch((e: unknown) => {
          if (!control.signal.aborted) setZip({ fase: "error", mensaje: mensajeDescarga(e), reintentable: true });
        });
    }, INTERVALO_SONDEO_ZIP_MS);
    return () => {
      clearTimeout(temporizador);
      control.abort();
    };
  }, [diagnosticoId, enCurso]);

  async function pedir() {
    setZip({ fase: "pidiendo" });
    try {
      const ev = await pedirZip(diagnosticoId);
      if (montado.current) setZip(faseDe(ev));
    } catch (e) {
      if (!montado.current) return;
      const sinTerminados = e instanceof ApiError && e.status === 409 && e.code === "SIN_VEHICULOS_TERMINADOS";
      setZip({ fase: "error", mensaje: mensajeDescarga(e), reintentable: !sinTerminados });
    }
  }

  function abrirSelector() {
    setErrorExcel(null);
    setSelectorAbierto(true);
  }

  function alTerminarExcel({ errorDescarga, noGuardada: pendiente }: ResultadoDescargaExcel) {
    setSelectorAbierto(false);
    setErrorExcel(errorDescarga);
    setNoGuardada(pendiente);
    setFallosGuardado(0);
  }

  async function guardarDeNuevo() {
    if (!noGuardada || guardando) return;
    setGuardando(true);
    try {
      await guardarPreferenciaColumnas(noGuardada);
      if (montado.current) setNoGuardada(null);
    } catch {
      // El aviso pasa a error y sigue con «Guardar de nuevo»: el usuario puede volver a intentarlo.
      if (montado.current) setFallosGuardado((n) => n + 1);
    } finally {
      if (montado.current) setGuardando(false);
    }
  }

  if (!puedeDescargar) return null;

  const ocupado = zip.fase === "pidiendo" || zip.fase === "preparando";
  // Un lote sin lanzar no tiene nada que descargar (la API responde 409 LOTE_SIN_LANZAR / SIN_VEHICULOS_TERMINADOS).
  const sinLanzar = estadoLote === "CREADO";
  const estado = textoEstado(zip);

  return (
    <section aria-label="Descargas del lote" className="flex flex-col gap-3">
      <div className="flex flex-wrap items-center gap-3">
        <button type="button" aria-haspopup="dialog" onClick={abrirSelector} className={BOTON_SECUNDARIO_CLS}>
          <Icono nombre="reporte-detallado" className="h-4 w-4" />
          Excel del lote
        </button>
        <button type="button" onClick={() => void pedir()} disabled={ocupado || sinLanzar} aria-busy={ocupado} className={BOTON_SECUNDARIO_CLS}>
          {/* HU #14562 · M7: glifo propio de Diagnóstico para el ZIP de evidencias. */}
          <IconoDxDescargarZip tamano={16} />
          PDF de todos (ZIP)
        </button>
        {zip.fase === "lista" && (
          <a
            href={urlArchivoZip(diagnosticoId, zip.ev.id)}
            download
            onClick={archivoZip.alHacerClic}
            aria-busy={archivoZip.descargando || undefined}
            className={BOTON_PRIMARIO_CLS}
          >
            <Icono nombre="nube-bajar" className="h-4 w-4" />
            Descargar el ZIP
          </a>
        )}
      </div>

      {/* La región vive siempre en el DOM (vacía e invisible si no hay ZIP) para que el lector de pantalla anuncie cada cambio. */}
      <p role="status" aria-live="polite" aria-label="Estado del ZIP" className={estado ? "text-sm font-medium text-muted-foreground" : "sr-only"}>
        {estado}
      </p>

      {zip.fase === "error" && (
        <InlineAlert
          tone={zip.reintentable ? "error" : "warning"}
          title={zip.reintentable ? "No se completó el ZIP" : "Todavía no hay PDF para el ZIP"}
          action={
            zip.reintentable ? (
              <button type="button" onClick={() => void pedir()} className={BOTON_REINTENTAR_CLS}>
                Reintentar
              </button>
            ) : undefined
          }
        >
          {zip.mensaje}
        </InlineAlert>
      )}
      {errorExcel && (
        <InlineAlert tone="error" title="No se descargó el Excel">
          {errorExcel}
        </InlineAlert>
      )}
      {noGuardada && (
        <InlineAlert
          key={fallosGuardado}
          tone={fallosGuardado > 0 ? "error" : "warning"}
          title={fallosGuardado > 0 ? "Otra vez no se pudo guardar tu selección de columnas" : "No se guardó tu selección de columnas"}
          action={
            <button type="button" onClick={() => void guardarDeNuevo()} aria-busy={guardando || undefined} className={BOTON_REINTENTAR_CLS}>
              Guardar de nuevo
            </button>
          }
        >
          {/* «El Excel se descargó» solo si la descarga arrancó; si también falló, el error del Excel ya va arriba. */}
          {errorExcel
            ? "La próxima vez el selector abrirá con la selección anterior."
            : "El Excel se descargó con las columnas que elegiste. La próxima vez el selector abrirá con la selección anterior."}
        </InlineAlert>
      )}
      {archivoZip.error && (
        <InlineAlert tone="error" title="No se descargó el ZIP">
          {archivoZip.error}
        </InlineAlert>
      )}
      {selectorAbierto && (
        <DialogoColumnasExcel
          diagnosticoId={diagnosticoId}
          columnasGrilla={columnasGrilla}
          onCerrar={() => setSelectorAbierto(false)}
          onTerminar={alTerminarExcel}
        />
      )}
    </section>
  );
}
