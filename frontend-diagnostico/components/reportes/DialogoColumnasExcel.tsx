"use client";

import { useEffect, useId, useMemo, useRef, useState } from "react";
import { buttonClass } from "@flit/ui/Button";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import { Modal } from "@flit/ui/Modal";
import { AYUDA_CLS, BOTON_PRIMARIO_CLS, BOTON_REINTENTAR_CLS, BOTON_SECUNDARIO_CLS, ETIQUETA_CLS, MARCA_CLS } from "@/components/configuracion/estilos";
import { fechaDelDato } from "@/components/tablero/CeldaSemaforo";
import { descargarArchivo, mensajeDescarga, urlExcelLote } from "@/lib/reportes/api";
import {
  codigosDe,
  guardarPreferenciaColumnas,
  gruposDelLote,
  leerPreferenciaColumnas,
  type PreferenciaColumnasExcel,
} from "@/lib/reportes/columnasExcel";
import type { ColumnasGrilla } from "@/lib/tablero/api";

export const MENSAJE_SIN_COLUMNAS = "Selecciona al menos una columna para descargar el Excel.";

/** Retardo del anuncio del contador: así el lector no lo repite en cada casilla (la casilla ya anuncia su estado). */
export const RETARDO_ANUNCIO_CONTADOR_MS = 400;

/** Qué pasó al pulsar «Descargar Excel»: el texto del error de la descarga y la selección que el PUT no guardó. */
export interface ResultadoDescargaExcel {
  errorDescarga: string | null;
  /** Selección sobre todo el catálogo que no se pudo guardar (para «Guardar de nuevo»); null si se guardó o no hacía falta. */
  noGuardada: string[] | null;
}

export interface DialogoColumnasExcelProps {
  diagnosticoId: string;
  /** `grilla.columnas` del lote: decide qué grupos de fuente se muestran. */
  columnasGrilla: ColumnasGrilla;
  /** Cancelar, X o Esc: sin guardar. */
  onCerrar: () => void;
  /** Tras la descarga (bien o mal): quien lo monta lo cierra y pinta los avisos. */
  onTerminar: (resultado: ResultadoDescargaExcel) => void;
}

type Carga = { fase: "cargando" } | { fase: "error" } | { fase: "lista"; pref: PreferenciaColumnasExcel };
type Marca = "todas" | "mixto" | "ninguna";

const BOTON_TERCIARIO_CLS = buttonClass({ variant: "ghost", size: "sm", className: "text-sm" });
/** `aria-disabled` deja el botón en el orden de Tab; solo cambia su aspecto. */
const INACTIVO_CLS = "aria-disabled:cursor-not-allowed aria-disabled:opacity-60";

const textoContador = (n: number, m: number) => `${n} de ${m} columnas`;

function marcaDe(codigos: readonly string[], seleccion: ReadonlySet<string>): Marca {
  const n = codigos.filter((c) => seleccion.has(c)).length;
  return n === 0 ? "ninguna" : n === codigos.length ? "todas" : "mixto";
}

/** Casilla de tres estados: el «mixto» se pinta con `indeterminate`, que el lector expone como `aria-checked="mixed"`. */
function CasillaTriestado({
  marca,
  onCambiar,
  autofoco,
  inputRef,
}: {
  marca: Marca;
  onCambiar: () => void;
  autofoco?: boolean;
  inputRef?: React.RefObject<HTMLInputElement | null>;
}) {
  const propio = useRef<HTMLInputElement>(null);
  const ref = inputRef ?? propio;
  useEffect(() => {
    if (ref.current) ref.current.indeterminate = marca === "mixto";
  }, [marca, ref]);
  return <input ref={ref} type="checkbox" checked={marca === "todas"} onChange={onCambiar} data-autofocus={autofoco || undefined} className={MARCA_CLS} />;
}

/**
 * Selector de columnas del Excel del lote (HU #14814, spec-ui F#14804). Lee la preferencia del usuario y muestra «Datos del
 * vehículo», las fuentes que consulta este lote y «Otros», con casillas tri-estado por grupo y global, y el contador «N de M
 * columnas». «Descargar Excel» guarda con PUT solo si la selección cambió (sobre todo el catálogo: lo no mostrado se envía tal
 * como se leyó) y baja el Excel con las visibles marcadas; si el PUT falla, descarga igual y lo informa. Sin ninguna marcada
 * no deja descargar. Si no se pudo leer la preferencia, descarga sin `columnas` (el servidor aplica la guardada o todas).
 */
export function DialogoColumnasExcel({ diagnosticoId, columnasGrilla, onCerrar, onTerminar }: DialogoColumnasExcelProps) {
  const [carga, setCarga] = useState<Carga>({ fase: "cargando" });
  const [intento, setIntento] = useState(0);
  const [seleccion, setSeleccion] = useState<ReadonlySet<string>>(new Set());
  const [anuncio, setAnuncio] = useState("");
  const [ocupado, setOcupado] = useState(false);
  const globalRef = useRef<HTMLInputElement>(null);
  const avisoId = useId();
  const tituloId = useId();

  // La grilla se vuelve a leer mientras el lote avanza: su objeto `columnas` cambia de identidad sin cambiar de valor. Se lee
  // por ref para no volver a pedir la preferencia (ni borrar lo marcado) en cada sondeo.
  const columnasRef = useRef(columnasGrilla);
  useEffect(() => {
    columnasRef.current = columnasGrilla;
  });

  useEffect(() => {
    const control = new AbortController();
    leerPreferenciaColumnas(control.signal)
      .then((pref) => {
        if (control.signal.aborted) return;
        const elegidas = new Set(pref.columnas);
        const visibles = codigosDe(gruposDelLote(pref.catalogo, columnasRef.current));
        setSeleccion(elegidas);
        setAnuncio(textoContador(visibles.filter((c) => elegidas.has(c)).length, visibles.length));
        setCarga({ fase: "lista", pref });
      })
      .catch(() => {
        if (!control.signal.aborted) setCarga({ fase: "error" });
      });
    return () => control.abort();
  }, [intento]);

  const pref = carga.fase === "lista" ? carga.pref : null;
  const grupos = useMemo(() => (pref ? gruposDelLote(pref.catalogo, columnasGrilla) : []), [pref, columnasGrilla]);
  const visibles = useMemo(() => codigosDe(grupos), [grupos]);
  const catalogo = useMemo(() => (pref ? codigosDe(pref.catalogo) : []), [pref]);
  const marcadas = visibles.filter((c) => seleccion.has(c)).length;
  const contador = textoContador(marcadas, visibles.length);
  const todoMarcado = catalogo.length > 0 && catalogo.every((c) => seleccion.has(c));
  const sinColumnas = pref !== null && marcadas === 0;
  const descargaInactiva = carga.fase === "cargando" || sinColumnas;

  // El contador visible cambia al instante; la región viva lo anuncia con retardo (cambios masivos, no cada casilla).
  useEffect(() => {
    if (!pref) return;
    const t = setTimeout(() => setAnuncio(contador), RETARDO_ANUNCIO_CONTADOR_MS);
    return () => clearTimeout(t);
  }, [contador, pref]);

  // Al terminar de cargar, el foco pasa a «Todas las columnas» solo si sigue en el panel (o se perdió con el Reintentar).
  useEffect(() => {
    if (carga.fase !== "lista") return;
    const casilla = globalRef.current;
    if (!casilla) return;
    const panel = casilla.closest('[role="dialog"]');
    const activo = document.activeElement;
    if (!activo || activo === document.body || (panel?.contains(activo) && activo.getAttribute("tabindex") === "-1")) casilla.focus();
  }, [carga.fase]);

  function alternar(codigos: readonly string[]) {
    const marca = marcaDe(codigos, seleccion);
    setSeleccion((previa) => {
      const siguiente = new Set(previa);
      for (const c of codigos) {
        if (marca === "todas") siguiente.delete(c);
        else siguiente.add(c);
      }
      return siguiente;
    });
  }

  function reintentar() {
    setCarga({ fase: "cargando" });
    setIntento((n) => n + 1);
  }

  async function descargar() {
    if (descargaInactiva || ocupado) return;
    setOcupado(true);
    let noGuardada: string[] | null = null;
    let columnas: string[] | undefined;
    if (pref) {
      const total = catalogo.filter((c) => seleccion.has(c));
      columnas = visibles.filter((c) => seleccion.has(c));
      const leidas = new Set(pref.columnas);
      const cambio = total.length !== leidas.size || total.some((c) => !leidas.has(c));
      if (cambio) {
        try {
          await guardarPreferenciaColumnas(total);
        } catch {
          noGuardada = total;
        }
      }
    }
    let errorDescarga: string | null = null;
    try {
      await descargarArchivo(urlExcelLote(diagnosticoId, columnas), `diagnostico-${diagnosticoId.slice(0, 8)}.xlsx`);
    } catch (e) {
      errorDescarga = mensajeDescarga(e);
    }
    onTerminar({ errorDescarga, noGuardada });
  }

  const pie = (
    <div className="flex flex-col gap-3">
      {sinColumnas && (
        <InlineAlert id={avisoId} tone="warning" compact>
          {MENSAJE_SIN_COLUMNAS}
        </InlineAlert>
      )}
      <div className="flex flex-wrap items-center justify-between gap-3">
        <button
          type="button"
          onClick={() => {
            if (pref && !todoMarcado && !ocupado) setSeleccion(new Set(catalogo));
          }}
          aria-disabled={!pref || todoMarcado || ocupado || undefined}
          className={`${BOTON_TERCIARIO_CLS} ${INACTIVO_CLS}`}
        >
          Restablecer
        </button>
        <div className="flex flex-wrap items-center gap-3">
          <button
            type="button"
            onClick={() => {
              if (!ocupado) onCerrar();
            }}
            aria-disabled={ocupado || undefined}
            className={`${BOTON_SECUNDARIO_CLS} ${INACTIVO_CLS}`}
          >
            Cancelar
          </button>
          <button
            type="button"
            onClick={() => void descargar()}
            aria-disabled={descargaInactiva || undefined}
            aria-busy={ocupado || undefined}
            aria-describedby={sinColumnas ? avisoId : undefined}
            className={`${BOTON_PRIMARIO_CLS} ${INACTIVO_CLS}`}
          >
            Descargar Excel
          </button>
        </div>
      </div>
    </div>
  );

  return (
    <Modal
      open
      onClose={onCerrar}
      title="Columnas del Excel"
      description="Elige las columnas de la hoja «Vehículos». Las hojas «Diagnóstico» y «Consultas» salen completas."
      size="lg"
      busy={ocupado}
      footer={pie}
    >
      {carga.fase === "cargando" && <VehicleLoader label="Cargando columnas…" />}

      {carga.fase === "error" && (
        <InlineAlert
          tone="error"
          title="No se cargaron tus columnas"
          action={
            <button type="button" onClick={reintentar} className={BOTON_REINTENTAR_CLS}>
              Reintentar
            </button>
          }
        >
          Puedes reintentar o descargar con tu selección guardada.
        </InlineAlert>
      )}

      {pref && (
        <div className="flex flex-col gap-3">
          <div className="flex flex-col gap-1 border-b border-[color:var(--di-divider)] pb-3">
            <div className="flex flex-wrap items-center justify-between gap-3">
              <label className="inline-flex min-h-6 items-center gap-2">
                <CasillaTriestado marca={marcaDe(visibles, seleccion)} onCambiar={() => alternar(visibles)} autofoco inputRef={globalRef} />
                <span className={ETIQUETA_CLS}>Todas las columnas</span>
              </label>
              <span data-testid="contador-columnas" aria-hidden="true" className="text-sm font-semibold tabular-nums text-muted-foreground">
                {contador}
              </span>
              <span data-testid="contador-anuncio" role="status" aria-live="polite" aria-atomic="true" className="sr-only">
                {anuncio}
              </span>
            </div>
            <p className={AYUDA_CLS}>
              {pref.guardada && pref.actualizada_en
                ? `Selección guardada el ${fechaDelDato(pref.actualizada_en)}.`
                : "Aún no has guardado una selección: vienen todas marcadas."}
            </p>
          </div>

          <div className="flex max-h-[55vh] flex-col gap-4 overflow-y-auto">
            {grupos.map((g, i) => {
              const codigos = g.columnas.map((c) => c.codigo);
              const n = codigos.filter((c) => seleccion.has(c)).length;
              const nombreId = `${tituloId}-${g.grupo}`;
              return (
                <fieldset key={g.grupo} aria-labelledby={nombreId} className={`flex flex-col gap-2 ${i > 0 ? "border-t border-[color:var(--di-divider)] pt-4" : ""}`}>
                  <legend className="flex flex-wrap items-center gap-x-2 gap-y-1">
                    <label className="inline-flex min-h-6 items-center gap-2">
                      <CasillaTriestado marca={marcaDe(codigos, seleccion)} onCambiar={() => alternar(codigos)} />
                      <span id={nombreId} className={ETIQUETA_CLS}>
                        {g.titulo}
                      </span>
                    </label>
                    <span className={AYUDA_CLS}>
                      ({n} de {codigos.length})
                    </span>
                  </legend>
                  <ul className="grid grid-cols-1 gap-2 sm:grid-cols-2 lg:grid-cols-3">
                    {g.columnas.map((c) => (
                      <li key={c.codigo}>
                        <label className="flex min-h-6 items-center gap-2 text-sm text-flit-primary">
                          <input type="checkbox" checked={seleccion.has(c.codigo)} onChange={() => alternar([c.codigo])} className={MARCA_CLS} />
                          {c.titulo}
                        </label>
                      </li>
                    ))}
                  </ul>
                </fieldset>
              );
            })}
          </div>
        </div>
      )}
    </Modal>
  );
}
