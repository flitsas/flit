"use client";

import { useRouter, useSearchParams } from "next/navigation";
import { useCallback, useEffect, useId, useRef, useState } from "react";
import { Button } from "@flit/ui/Button";
import { useToast } from "@/components/admin/Toast";
import { UiStateBoundary } from "@/components/admin/UiStateBoundary";
import { INPUT_CLS, LABEL_CLS } from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import { CreateButton } from "@/components/atom/CreateButton";
import { InlineAlert } from "@/components/atom/InlineAlert";
import {
  codigoError,
  detallesError,
  esSinPermiso,
  listarAniosTarifario,
  listarCargasTarifario,
  listarCobrosAdicionales,
  listarFilasTarifario,
  mensajeErrorTarifario,
  obtenerCargaTarifario,
  previsualizarTarifario,
  TEXTO_PREVIEW_DESACTUALIZADA,
  TEXTO_SIN_ACCESO_TARIFARIO,
  type AniosTarifario,
  type OtAdditionalCharge,
  type OtTariffImport,
} from "@/lib/api/admin-ot-tarifario";
import { CargaTarifarioCard, type ErrorArchivo } from "./CargaTarifarioCard";
import { CobrosAdicionalesSection } from "./CobrosAdicionalesSection";
import { ConfirmarCargaTarifarioModal } from "./ConfirmarCargaTarifarioModal";
import { MarcaImpuesto } from "./MarcaImpuesto";
import { NuevoAnioModal } from "./NuevoAnioModal";
import { OtTarifarioFilas } from "./OtTarifarioFilas";
import { estaDesactualizado, OtTarifarioHistorial } from "./OtTarifarioHistorial";
import { useCarga } from "./useCarga";
import { MarcoVistaPrevia, VistaPreviaTarifario } from "./VistaPreviaTarifario";

const deMayorAMenor = (lista: AniosTarifario) => lista.items.map((a) => a.year).sort((a, b) => b - a);

/** `?year=` si existe en la lista; si no, el año en curso; si no, el más reciente. */
function anioInicial(pedido: string | null, lista: AniosTarifario): number | null {
  const anios = deMayorAMenor(lista);
  return anios.find((a) => String(a) === pedido) ?? anios.find((a) => a === lista.currentYear) ?? anios[0] ?? null;
}

/** Pestaña Tarifario del organismo: año, marca de impuesto, carga del Excel, filas vigentes, cobros adicionales e historial (HU #15295, #15296, #15318, #15319). */
export function OtTarifarioSection({ transitOfficeId }: { transitOfficeId: string }) {
  const router = useRouter();
  const search = useSearchParams();
  const { show } = useToast();
  const idAnio = useId();
  const selectorRef = useRef<HTMLSelectElement>(null);
  /** El servidor negó el permiso: no queda nada que ver ni que hacer en la pestaña. */
  const [sinAcceso, setSinAcceso] = useState(false);
  const negarAcceso = useCallback(() => setSinAcceso(true), []);
  const { status, datos: lista, recargar, reemplazar } = useCarga(listarAniosTarifario, negarAcceso);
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

  if (sinAcceso) return <InlineAlert tone="error">{TEXTO_SIN_ACCESO_TARIFARIO}</InlineAlert>;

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
              onSinAcceso={negarAcceso}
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

/** Referencia estable: la tabla memoriza sus filtros por lista. */
const SIN_COBROS: OtAdditionalCharge[] = [];

type DestinoFoco = "preview" | "error" | "zona" | "filas" | "cobros";

function TarifarioDelAnio({
  transitOfficeId,
  anio,
  ocupado,
  onOcupado,
  guardandoMarca,
  onGuardandoMarca,
  onSinAcceso,
}: {
  transitOfficeId: string;
  anio: number;
  ocupado: boolean;
  onOcupado: (ocupado: boolean) => void;
  /** Se está guardando la marca de impuesto; no cuenta como lectura del archivo. */
  guardandoMarca: boolean;
  onGuardandoMarca: (guardando: boolean) => void;
  onSinAcceso: () => void;
}) {
  const { show } = useToast();
  const filas = useCarga(
    useCallback((signal: AbortSignal) => listarFilasTarifario(transitOfficeId, anio, signal), [transitOfficeId, anio]),
    onSinAcceso,
  );
  const historial = useCarga(
    useCallback((signal: AbortSignal) => listarCargasTarifario(transitOfficeId, anio, signal), [transitOfficeId, anio]),
    onSinAcceso,
  );
  const cobros = useCarga(
    useCallback((signal: AbortSignal) => listarCobrosAdicionales(transitOfficeId, anio, signal), [transitOfficeId, anio]),
    onSinAcceso,
  );
  const [archivo, setArchivo] = useState<File | null>(null);
  const [error, setError] = useState<ErrorArchivo | null>(null);
  const [preview, setPreview] = useState<OtTariffImport | null>(null);
  /** Carga del historial cuyo detalle se está pidiendo o no se pudo leer; `error` es el motivo y `noExiste`, que reintentar no sirve. */
  const [retomada, setRetomada] = useState<{ lote: OtTariffImport; error: string | null; noExiste?: boolean } | null>(
    null,
  );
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
  const cobrosRef = useRef<HTMLHeadingElement>(null);
  const lecturaRef = useRef<AbortController | null>(null);

  useEffect(() => () => lecturaRef.current?.abort(), []);

  // El destino puede montarse o desplegarse en el mismo render que lo pide; por eso el foco va en un efecto.
  useEffect(() => {
    if (!foco) return;
    if (foco.destino === "preview") previewRef.current?.focus();
    else if (foco.destino === "error") errorRef.current?.focus();
    else if (foco.destino === "filas") filasRef.current?.focus();
    else if (foco.destino === "cobros") cobrosRef.current?.focus();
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
  const abierta = abiertaElegida ?? (preview !== null || retomada !== null || (filas.status === "ready" && items.length === 0));

  const enfocarFilas = () => setFoco({ destino: "filas" });
  const enfocarCobros = () => setFoco({ destino: "cobros" });

  /** Una fila o un cobro cambió: la vista previa se calculó con lo anterior y no se espera a que lo diga `isStale`. */
  function alCambiarTarifario() {
    if (preview || retomada) setBloqueo(TEXTO_PREVIEW_DESACTUALIZADA);
    historial.recargar();
  }

  function limpiar(siguiente: File | null = null) {
    // Una lectura pendiente no puede reaparecer después sobre lo que se elige ahora.
    lecturaRef.current?.abort();
    setArchivo(siguiente);
    setError(null);
    setPreview(null);
    setRetomada(null);
    setBloqueo(null);
  }

  async function previsualizar() {
    if (!archivo) return;
    limpiar(archivo);
    const control = new AbortController();
    lecturaRef.current = control;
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

  /** El historial trae el resumen: la vista previa necesita el detalle completo (HU #15318). */
  async function retomar(lote: OtTariffImport) {
    limpiar();
    const control = new AbortController();
    lecturaRef.current = control;
    setRetomada({ lote, error: null });
    setAbiertaElegida(true);
    setFoco({ destino: "preview" });
    try {
      const detalle = await obtenerCargaTarifario(transitOfficeId, anio, lote.id, control.signal);
      if (control.signal.aborted) return;
      setRetomada(null);
      setPreview(detalle);
      if (detalle.status === "preview") return;
      // Otra persona ya la confirmó: el historial que se ve también quedó atrás.
      setBloqueo("Esta vista previa ya no se puede confirmar.");
      historial.recargar();
    } catch (err) {
      if (control.signal.aborted) return;
      if (esSinPermiso(err)) return onSinAcceso();
      setRetomada({
        lote,
        error: mensajeErrorTarifario(err, "No se pudo cargar la vista previa. Inténtalo de nuevo."),
        noExiste: codigoError(err) === "importacion_no_encontrada",
      });
    }
  }

  function alConfirmar() {
    setConfirmando(false);
    limpiar();
    setAbiertaElegida(false);
    show("Tarifario cargado.");
    filas.recargar();
    cobros.recargar();
    historial.recargar();
    enfocarFilas();
  }

  function alBloquear(motivo: string) {
    setBloqueo(motivo);
    filas.recargar();
    cobros.recargar();
    historial.recargar();
  }

  function cerrarConfirmacion() {
    setConfirmando(false);
    // Con el lote bloqueado ya no existe el botón que abrió el modal.
    if (motivoBloqueo) setFoco({ destino: "preview" });
  }

  const pasoActual = confirmando ? 3 : preview || retomada ? 2 : archivo ? 1 : 0;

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
          (preview || retomada) && (
            <MarcoVistaPrevia tituloRef={previewRef}>
              {retomada && !retomada.error && (
                <p role="status" className="text-sm">
                  Cargando la vista previa…
                </p>
              )}
              {retomada?.error && (
                <InlineAlert
                  tone="error"
                  action={
                    !retomada.noExiste && (
                      <Button size="sm" variant="secondary" onClick={() => void retomar(retomada.lote)}>
                        Reintentar
                      </Button>
                    )
                  }
                >
                  {retomada.error}
                </InlineAlert>
              )}
              {preview && (
                <VistaPreviaTarifario
                  lote={preview}
                  bloqueo={motivoBloqueo}
                  ocupado={guardandoMarca}
                  onDescartar={() => {
                    setPreview(null);
                    setBloqueo(null);
                    setAbiertaElegida(true);
                    setFoco({ destino: "zona" });
                  }}
                  onConfirmar={() => setConfirmando(true)}
                />
              )}
            </MarcoVistaPrevia>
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
        onCambio={(cambiar) => {
          filas.actualizar((d) => ({ ...d, items: cambiar(d.items) }));
          alCambiarTarifario();
        }}
        onRecargar={(cambioElTarifario) => {
          filas.recargar();
          enfocarFilas();
          if (cambioElTarifario) alCambiarTarifario();
        }}
        onSinAcceso={onSinAcceso}
        onEnfocarTitulo={enfocarFilas}
        tituloRef={filasRef}
      />
      <CobrosAdicionalesSection
        transitOfficeId={transitOfficeId}
        anio={anio}
        status={cobros.status}
        cobros={cobros.datos?.items ?? SIN_COBROS}
        ocupado={ocupado || guardandoMarca}
        onReintentar={cobros.recargar}
        onCambio={(vigentes) => {
          cobros.actualizar((d) => ({ ...d, items: vigentes }));
          alCambiarTarifario();
        }}
        onRecargar={(cambioElTarifario) => {
          cobros.recargar();
          enfocarCobros();
          if (cambioElTarifario) alCambiarTarifario();
        }}
        onSinAcceso={onSinAcceso}
        onEnfocarTitulo={enfocarCobros}
        tituloRef={cobrosRef}
      />
      <OtTarifarioHistorial
        anio={anio}
        status={historial.status}
        lotes={lotes}
        ocupado={ocupado}
        onReintentar={historial.recargar}
        onRetomar={(lote) => void retomar(lote)}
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
