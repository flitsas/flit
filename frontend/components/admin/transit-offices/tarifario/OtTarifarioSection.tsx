"use client";

import { useRouter, useSearchParams } from "next/navigation";
import { useCallback, useEffect, useId, useRef, useState } from "react";
import { useToast } from "@/components/admin/Toast";
import { UiStateBoundary } from "@/components/admin/UiStateBoundary";
import { INPUT_CLS, LABEL_CLS, esAborto } from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import { CreateButton } from "@/components/atom/CreateButton";
import { InlineAlert } from "@/components/atom/InlineAlert";
import {
  detallesError,
  listarAniosTarifario,
  listarCargasTarifario,
  listarFilasTarifario,
  mensajeErrorTarifario,
  previsualizarTarifario,
  TEXTO_PREVIEW_DESACTUALIZADA,
  type AniosTarifario,
  type OtTariffImport,
} from "@/lib/api/admin-ot-tarifario";
import { CargaTarifarioCard, type ErrorArchivo } from "./CargaTarifarioCard";
import { ConfirmarCargaTarifarioModal } from "./ConfirmarCargaTarifarioModal";
import { MarcaImpuesto } from "./MarcaImpuesto";
import { NuevoAnioModal } from "./NuevoAnioModal";
import { OtTarifarioFilas } from "./OtTarifarioFilas";
import { estaDesactualizado, OtTarifarioHistorial } from "./OtTarifarioHistorial";
import { VistaPreviaTarifario } from "./VistaPreviaTarifario";

interface Carga<T> {
  status: "loading" | "error" | "ready";
  datos: T | null;
}

/** Lectura cancelable de un bloque. Al recargar conserva los datos anteriores en `datos`. */
function useCarga<T>(pedir: (signal: AbortSignal) => Promise<T>) {
  const [estado, setEstado] = useState<Carga<T>>({ status: "loading", datos: null });
  const [intento, setIntento] = useState(0);

  useEffect(() => {
    const control = new AbortController();
    pedir(control.signal).then(
      (datos) => {
        if (!control.signal.aborted) setEstado({ status: "ready", datos });
      },
      (err: unknown) => {
        if (!control.signal.aborted && !esAborto(err)) setEstado((e) => ({ ...e, status: "error" }));
      },
    );
    return () => control.abort();
  }, [pedir, intento]);

  const recargar = useCallback(() => {
    setEstado((e) => ({ ...e, status: "loading" }));
    setIntento((n) => n + 1);
  }, []);
  const reemplazar = useCallback((datos: T) => setEstado({ status: "ready", datos }), []);
  /** Cambia una parte de lo leído sin tocar el estado de la lectura. */
  const actualizar = useCallback(
    (cambiar: (datos: T) => T) => setEstado((e) => (e.datos === null ? e : { ...e, datos: cambiar(e.datos) })),
    [],
  );

  return { ...estado, recargar, reemplazar, actualizar };
}

const deMayorAMenor = (lista: AniosTarifario) => lista.items.map((a) => a.year).sort((a, b) => b - a);

/** `?year=` si existe en la lista; si no, el año en curso; si no, el más reciente. */
function anioInicial(pedido: string | null, lista: AniosTarifario): number | null {
  const anios = deMayorAMenor(lista);
  return anios.find((a) => String(a) === pedido) ?? anios.find((a) => a === lista.currentYear) ?? anios[0] ?? null;
}

/** Pestaña Tarifario del organismo: año, marca de impuesto, carga del Excel, filas vigentes e historial (HU #15295, #15296). */
export function OtTarifarioSection({ transitOfficeId }: { transitOfficeId: string }) {
  const router = useRouter();
  const search = useSearchParams();
  const { show } = useToast();
  const idAnio = useId();
  const selectorRef = useRef<HTMLSelectElement>(null);
  const { status, datos: lista, recargar, reemplazar } = useCarga(listarAniosTarifario);
  const [elegido, setElegido] = useState<number | null>(null);
  /** Se está leyendo el archivo. */
  const [ocupado, setOcupado] = useState(false);
  const [guardandoMarca, setGuardandoMarca] = useState(false);
  const [creando, setCreando] = useState(false);
  const [creados, setCreados] = useState(0);

  // Tras crear un año, el foco va al selector: el botón que abrió el modal puede haber desaparecido.
  useEffect(() => {
    if (creados > 0) selectorRef.current?.focus();
  }, [creados]);

  function elegirAnio(anio: number) {
    setElegido(anio);
    const url = new URL(window.location.href);
    url.searchParams.set("year", String(anio));
    router.replace(`${url.pathname}${url.search}`, { scroll: false });
  }

  const anios = lista ? deMayorAMenor(lista) : [];
  const anio = lista ? (elegido ?? anioInicial(search.get("year"), lista)) : null;
  const nuevoAnio = <CreateButton label="Nuevo año" onClick={() => setCreando(true)} disabled={ocupado || guardandoMarca} />;

  return (
    <div className="flex flex-col gap-6">
      <InlineAlert tone="info" vivo={false}>
        El tarifario es de este organismo y de un año. Solo Super Admin lo administra.
      </InlineAlert>

      <UiStateBoundary
        status={status === "ready" && anios.length === 0 ? "empty" : status}
        emptyMessage="Aún no hay años tarifarios. Crea el primero para cargar el tarifario."
        emptyCta={nuevoAnio}
        errorMessage="No se pudieron cargar los años tarifarios."
        onRetry={recargar}
      >
        {anio !== null && (
          <>
            <div className="flex flex-col items-start gap-3 sm:flex-row sm:items-end">
              <div className="w-full sm:w-48">
                <label htmlFor={idAnio} className={LABEL_CLS}>
                  Año tarifario
                </label>
                <select
                  id={idAnio}
                  ref={selectorRef}
                  value={anio}
                  onChange={(e) => elegirAnio(Number(e.target.value))}
                  disabled={ocupado || guardandoMarca}
                  className={`${INPUT_CLS} disabled:cursor-not-allowed disabled:opacity-60`}
                >
                  {anios.map((a) => (
                    <option key={a} value={a}>
                      {a}
                    </option>
                  ))}
                </select>
              </div>
              {nuevoAnio}
            </div>
            {/* La clave descarta archivo, vista previa y página, y cancela las peticiones del año anterior. */}
            <TarifarioDelAnio
              key={anio}
              transitOfficeId={transitOfficeId}
              anio={anio}
              ocupado={ocupado}
              onOcupado={setOcupado}
              guardandoMarca={guardandoMarca}
              onGuardandoMarca={setGuardandoMarca}
            />
          </>
        )}
      </UiStateBoundary>

      {creando && lista && (
        <NuevoAnioModal
          propuesto={anios.length > 0 ? anios[0] + 1 : lista.currentYear}
          onClose={() => setCreando(false)}
          onCreado={(nuevo) => {
            reemplazar({ ...lista, items: [...lista.items, nuevo] });
            elegirAnio(nuevo.year);
            setCreando(false);
            setCreados((n) => n + 1);
            show(`Año ${nuevo.year} creado.`);
          }}
          onDuplicado={() => {
            // Fija el año visible: con la lista nueva, el año por defecto podría ser otro y se perdería la carga en curso.
            setElegido(anio);
            void listarAniosTarifario().then(reemplazar, () => undefined);
          }}
        />
      )}
    </div>
  );
}

type DestinoFoco = "preview" | "error" | "zona" | "filas";

function TarifarioDelAnio({
  transitOfficeId,
  anio,
  ocupado,
  onOcupado,
  guardandoMarca,
  onGuardandoMarca,
}: {
  transitOfficeId: string;
  anio: number;
  ocupado: boolean;
  onOcupado: (ocupado: boolean) => void;
  /** Se está guardando la marca de impuesto; no cuenta como lectura del archivo. */
  guardandoMarca: boolean;
  onGuardandoMarca: (guardando: boolean) => void;
}) {
  const { show } = useToast();
  const filas = useCarga(
    useCallback((signal: AbortSignal) => listarFilasTarifario(transitOfficeId, anio, signal), [transitOfficeId, anio]),
  );
  const historial = useCarga(
    useCallback((signal: AbortSignal) => listarCargasTarifario(transitOfficeId, anio, signal), [transitOfficeId, anio]),
  );
  const [archivo, setArchivo] = useState<File | null>(null);
  const [error, setError] = useState<ErrorArchivo | null>(null);
  const [preview, setPreview] = useState<OtTariffImport | null>(null);
  /** Motivo que dio el servidor al rechazar la confirmación. */
  const [bloqueo, setBloqueo] = useState<string | null>(null);
  const [confirmando, setConfirmando] = useState(false);
  /** `null`: abierta solo si el año no tiene filas. */
  const [abiertaElegida, setAbiertaElegida] = useState<boolean | null>(null);
  const [foco, setFoco] = useState<{ destino: DestinoFoco } | null>(null);

  const previewRef = useRef<HTMLHeadingElement>(null);
  const errorRef = useRef<HTMLDivElement>(null);
  const zonaRef = useRef<HTMLFieldSetElement>(null);
  const filasRef = useRef<HTMLHeadingElement>(null);
  const lecturaRef = useRef<AbortController | null>(null);

  useEffect(() => () => lecturaRef.current?.abort(), []);

  // El destino puede montarse o desplegarse en el mismo render que lo pide; por eso el foco va en un efecto.
  useEffect(() => {
    if (!foco) return;
    if (foco.destino === "preview") previewRef.current?.focus();
    else if (foco.destino === "error") errorRef.current?.focus();
    else if (foco.destino === "filas") filasRef.current?.focus();
    // «Elegir archivo» es el primer botón de la zona de arrastre.
    else zonaRef.current?.querySelector("button")?.focus();
  }, [foco]);

  const items = filas.datos?.items ?? [];
  const lotes = historial.datos?.items ?? [];
  const desactualizada =
    preview !== null &&
    [preview, ...lotes.filter((l) => l.id === preview.id)].some((l) => estaDesactualizado(l, lotes));
  /** Único motivo de bloqueo de la vista previa y del modal de confirmar. */
  const motivoBloqueo = bloqueo ?? (desactualizada ? TEXTO_PREVIEW_DESACTUALIZADA : null);
  const abierta = abiertaElegida ?? (preview !== null || (filas.status === "ready" && items.length === 0));

  const enfocarFilas = () => setFoco({ destino: "filas" });

  function limpiar(siguiente: File | null = null) {
    setArchivo(siguiente);
    setError(null);
    setPreview(null);
    setBloqueo(null);
  }

  async function previsualizar() {
    if (!archivo) return;
    const control = new AbortController();
    lecturaRef.current = control;
    limpiar(archivo);
    setAbiertaElegida(true);
    onOcupado(true);
    try {
      const leido = await previsualizarTarifario(transitOfficeId, anio, archivo, control.signal);
      if (control.signal.aborted) return;
      setPreview(leido);
      setFoco({ destino: "preview" });
    } catch (err) {
      if (control.signal.aborted) return;
      setError({
        mensaje: mensajeErrorTarifario(err, "No se pudo completar la carga. Inténtalo de nuevo."),
        detalles: detallesError(err),
      });
      setFoco({ destino: "error" });
    } finally {
      onOcupado(false);
    }
    // El servidor también guarda los rechazos.
    historial.recargar();
  }

  function retomar(lote: OtTariffImport) {
    limpiar();
    setPreview(lote);
    setAbiertaElegida(true);
    setFoco({ destino: "preview" });
  }

  function alConfirmar() {
    setConfirmando(false);
    limpiar();
    setAbiertaElegida(false);
    show("Tarifario cargado.");
    filas.recargar();
    historial.recargar();
    enfocarFilas();
  }

  function alBloquear(motivo: string) {
    setBloqueo(motivo);
    filas.recargar();
    historial.recargar();
  }

  function cerrarConfirmacion() {
    setConfirmando(false);
    // Con el lote bloqueado ya no existe el botón que abrió el modal.
    if (motivoBloqueo) setFoco({ destino: "preview" });
  }

  const pasoActual = confirmando ? 3 : preview ? 2 : archivo ? 1 : 0;

  return (
    <>
      <MarcaImpuesto
        transitOfficeId={transitOfficeId}
        anio={anio}
        status={filas.status}
        cobra={filas.datos?.chargesTaxOrSemaforizacion ?? false}
        ocupado={ocupado}
        onRecargar={filas.recargar}
        onGuardando={onGuardandoMarca}
        onGuardada={(chargesTaxOrSemaforizacion) => {
          filas.actualizar((d) => ({ ...d, chargesTaxOrSemaforizacion }));
          // El servidor marca en el historial las vistas previas que este cambio deja atrás.
          historial.recargar();
        }}
      />
      <CargaTarifarioCard
        abierta={abierta}
        onAlternar={setAbiertaElegida}
        pasoActual={pasoActual}
        archivo={archivo}
        onArchivo={limpiar}
        leyendo={ocupado}
        onPrevisualizar={() => void previsualizar()}
        error={error}
        errorRef={errorRef}
        zonaRef={zonaRef}
        vistaPrevia={
          preview && (
            <VistaPreviaTarifario
              lote={preview}
              bloqueo={motivoBloqueo}
              ocupado={guardandoMarca}
              tituloRef={previewRef}
              onDescartar={() => {
                setPreview(null);
                setBloqueo(null);
                setAbiertaElegida(true);
                setFoco({ destino: "zona" });
              }}
              onConfirmar={() => setConfirmando(true)}
            />
          )
        }
      />
      <OtTarifarioFilas
        transitOfficeId={transitOfficeId}
        anio={anio}
        status={filas.status}
        filas={items}
        ocupado={ocupado || guardandoMarca}
        onReintentar={filas.recargar}
        onSubirExcel={() => {
          setAbiertaElegida(true);
          setFoco({ destino: "zona" });
        }}
        onFilaGuardada={(guardada) => {
          filas.actualizar((d) => ({ ...d, items: d.items.map((f) => (f.id === guardada.id ? guardada : f)) }));
          historial.recargar();
        }}
        onRecargar={() => {
          filas.recargar();
          enfocarFilas();
        }}
        onEnfocarTitulo={enfocarFilas}
        tituloRef={filasRef}
      />
      <OtTarifarioHistorial
        anio={anio}
        status={historial.status}
        lotes={lotes}
        ocupado={ocupado}
        onReintentar={historial.recargar}
        onRetomar={retomar}
      />
      {confirmando && preview && (
        <ConfirmarCargaTarifarioModal
          transitOfficeId={transitOfficeId}
          anio={anio}
          lote={preview}
          bloqueo={motivoBloqueo}
          onClose={cerrarConfirmacion}
          onConfirmado={alConfirmar}
          onBloqueado={alBloquear}
        />
      )}
    </>
  );
}
