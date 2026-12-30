"use client";

import { useId, useState, type DragEvent, type ReactNode, type RefObject } from "react";
import { Button } from "@flit/ui/Button";
import { PasosHorizontal, type EstadoPaso } from "@flit/ui/PasosHorizontal";
import { TarjetaPlegable } from "@flit/ui/TarjetaPlegable";
import { ZonaArrastre } from "@flit/ui/ZonaArrastre";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { HINT_CLS } from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import { RUTA_PLANTILLA_TARIFARIO, type DetalleCelda } from "@/lib/api/admin-ot-tarifario";
import { downloadFile } from "@/lib/api/download";
import { DetalleErroresArchivo } from "./DetalleErroresArchivo";

export interface ErrorArchivo {
  mensaje: string;
  detalles: DetalleCelda[];
}

const PASOS = ["Descargar plantilla", "Subir Excel", "Revisar vista previa", "Confirmar"];
const MAX_BYTES = 5 * 1024 * 1024;

const estadoPaso = (indice: number, actual: number): EstadoPaso =>
  indice < actual ? "hecho" : indice === actual ? "actual" : "pendiente";

/** Descarga de la plantilla, subida del Excel y vista previa, en una tarjeta plegable (HU #15295 §6). */
export function CargaTarifarioCard({
  abierta,
  onAlternar,
  pasoActual,
  archivo,
  onArchivo,
  leyendo,
  onPrevisualizar,
  error,
  errorRef,
  zonaRef,
  vistaPrevia,
}: {
  abierta: boolean;
  onAlternar: (abierta: boolean) => void;
  /** Índice del paso en curso, desde 0. */
  pasoActual: number;
  archivo: File | null;
  onArchivo: (archivo: File | null) => void;
  leyendo: boolean;
  onPrevisualizar: () => void;
  error: ErrorArchivo | null;
  errorRef: RefObject<HTMLDivElement | null>;
  zonaRef: RefObject<HTMLFieldSetElement | null>;
  vistaPrevia: ReactNode;
}) {
  const idError = useId();
  const [descargando, setDescargando] = useState(false);
  const [falloDescarga, setFalloDescarga] = useState(false);

  async function descargar() {
    setDescargando(true);
    setFalloDescarga(false);
    try {
      await downloadFile(RUTA_PLANTILLA_TARIFARIO, { fallbackFilename: "plantilla-tarifas-ot.xlsx" });
    } catch {
      setFalloDescarga(true);
    } finally {
      setDescargando(false);
    }
  }

  // `fieldset disabled` no frena el arrastre: mientras se lee un archivo, soltar otro no hace nada.
  const ignorarArrastre = leyendo
    ? (e: DragEvent) => {
        e.preventDefault();
        e.stopPropagation();
      }
    : undefined;

  return (
    <TarjetaPlegable titulo="Cargar tarifario desde Excel" nivelTitulo={2} abierta={abierta} onAlternar={onAlternar}>
      <div className="flex flex-col gap-5">
        <PasosHorizontal
          ariaLabel="Pasos para cargar el tarifario"
          // En el teléfono los cuatro pasos caben sin desplazarse.
          className="max-sm:px-0 max-sm:[&>li]:min-w-0 max-sm:[&>li>span>span:last-child]:px-0.5 max-sm:[&>li>span>span:last-child]:text-xs"
          pasos={PASOS.map((etiqueta, i) => ({ etiqueta, estado: estadoPaso(i, pasoActual) }))}
        />

        <div className="flex flex-col gap-2">
          <div className="flex flex-col items-start gap-2 sm:flex-row sm:items-center sm:gap-4">
            <Button variant="secondary" size="sm" cargando={descargando} onClick={() => void descargar()}>
              Descargar plantilla
            </Button>
            <p className={HINT_CLS}>
              {
                "Plantilla de 21 columnas. En el título escribe el organismo, el año y el código: Tarifas {OT} {año} (código {código})."
              }
            </p>
          </div>
          {falloDescarga && (
            <InlineAlert tone="error">No se pudo descargar la plantilla. Inténtalo de nuevo.</InlineAlert>
          )}
        </div>

        <fieldset
          ref={zonaRef}
          disabled={leyendo}
          onDragOverCapture={ignorarArrastre}
          onDropCapture={ignorarArrastre}
          className="m-0 min-w-0 border-0 p-0 disabled:opacity-60"
        >
          <ZonaArrastre
            etiqueta="Archivo Excel del tarifario"
            aceptar={[".xlsx"]}
            maxBytes={MAX_BYTES}
            archivo={archivo}
            onArchivo={onArchivo}
            ayuda="Archivo .xlsx de hasta 5 MB. El código del organismo y el año del archivo deben coincidir con esta pantalla."
          />
        </fieldset>

        {archivo && (
          <div>
            <Button size="sm" cargando={leyendo} onClick={onPrevisualizar}>
              {leyendo ? "Leyendo el archivo…" : "Previsualizar carga"}
            </Button>
          </div>
        )}

        {error && (
          <div className="flex flex-col gap-3">
            {/* Recibe el foco al terminar la lectura; por eso el aviso no es además región viva. */}
            <div
              ref={errorRef}
              role="group"
              aria-labelledby={idError}
              tabIndex={-1}
              className="focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--di-action)]"
            >
              <InlineAlert id={idError} tone="error" vivo={false}>
                {error.mensaje}
              </InlineAlert>
            </div>
            <DetalleErroresArchivo detalles={error.detalles} />
          </div>
        )}

        {vistaPrevia}
      </div>
    </TarjetaPlegable>
  );
}
