"use client";

import { useCallback, useEffect, useId, useState, type ReactNode } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import { Modal } from "@flit/ui/Modal";
import { SearchableSelect } from "@flit/ui/SearchableSelect";
import { SelectorSegmentado } from "@flit/ui/SelectorSegmentado";
import { AccionesFila } from "../AccionesFila";
import { ProgramarEnvio } from "./ProgramarEnvio";
import { useToast } from "../Toast";
import { WIZARD_INPUT, WIZARD_LABEL } from "../catalogo/wizard-field-styles";
import { ApiError } from "@/lib/api";
import type { Campo, ConsultaGuardada, FiltrosApi, MisConsultasRepositorio } from "@/lib/reportes/consulta-personalizada";
import { PRIMERO_GUARDAR, type ProgramacionRepositorio } from "@/lib/reportes/programacion";

const SIN_NOMBRE = "Escribe un nombre.";
type Tipo = ConsultaGuardada["tipo"];
type Dialogo = { modo: "guardar" } | { modo: "renombrar" | "borrar"; consulta: ConsultaGuardada } | null;

/** Las del sistema primero (en su orden) y las propias por nombre, como las entrega el servidor. */
function ordenar(lista: ConsultaGuardada[]): ConsultaGuardada[] {
  return [
    ...lista.filter((c) => c.tipo === "Sistema"),
    ...lista.filter((c) => c.tipo === "Propia").sort((a, b) => a.nombre.localeCompare(b.nombre, "es")),
  ];
}

function mensajeDe(error: unknown, generico: string): string {
  if (error instanceof ApiError && error.status >= 400 && error.status < 500) {
    const primero = Object.values(error.errores ?? {})[0]?.[0];
    if (primero) return primero;
  }
  return generico;
}

export interface MisConsultasProps {
  repo: MisConsultasRepositorio;
  /** Lo que se ve en pantalla y se guardaría. */
  actual: { filtros: FiltrosApi; campos: readonly Campo[] };
  /** Consulta elegida (o `null`): la maneja la pantalla para soltarla con «Limpiar». */
  elegidaId: string;
  onElegir: (id: string) => void;
  onAbrir: (consulta: ConsultaGuardada) => void;
  puedeGuardar: boolean;
  superAdmin?: boolean;
  envios?: ProgramacionRepositorio;
  /** Los filtros: van entre la fila de la consulta y las herramientas del resultado. */
  children?: ReactNode;
  /** Izquierda de la fila sobre la tabla (cuántas salieron y buscar). */
  resumen?: ReactNode;
  /** Controles del resultado que van antes de «Guardar consulta» (datos a incluir, Excel). */
  herramientas?: ReactNode;
  /** Aclaración corta bajo las herramientas; `id` para describir el control al que se refiere. */
  nota?: { id: string; texto: string };
}

/**
 * «Mis consultas» (HU #15168): elegir (Sistema/Propia) arriba de los filtros, y guardar/programar sobre la tabla.
 * Entre ambas filas van los filtros (`children`).
 */
export function MisConsultas({ repo, actual, elegidaId, onElegir, onAbrir, puedeGuardar, superAdmin, envios, children, resumen, herramientas, nota }: MisConsultasProps) {
  const base = useId();
  const avisar = useToast().show;
  const [lista, setLista] = useState<ConsultaGuardada[] | null>(null);
  const [falloLista, setFalloLista] = useState(false);
  const [intento, setIntento] = useState(0);
  const [tipo, setTipo] = useState<Tipo>("Sistema");
  const [dialogo, setDialogo] = useState<Dialogo>(null);
  const [nombre, setNombre] = useState("");
  const [error, setError] = useState("");
  const [ocupado, setOcupado] = useState(false);
  const [programando, setProgramando] = useState<ConsultaGuardada | null>(null);

  useEffect(() => {
    let vigente = true;
    repo
      .listar()
      .then((l) => {
        if (!vigente) return;
        setLista(l);
        setFalloLista(false);
      })
      .catch(() => vigente && setFalloLista(true));
    return () => {
      vigente = false;
    };
  }, [repo, intento]);

  // La consulta abierta se conserva al cambiar Sistema/Propia (sus filtros siguen en pantalla): el tipo solo filtra el combo.
  const elegida = lista?.find((c) => c.id === elegidaId) ?? null;

  const abrir = useCallback(
    (consulta: ConsultaGuardada) => {
      onElegir(consulta.id);
      onAbrir(consulta);
    },
    [onElegir, onAbrir],
  );

  const mostrar = (d: Dialogo, inicial = "") => {
    setNombre(inicial);
    setError("");
    setDialogo(d);
  };
  const cerrar = () => setDialogo(null);

  const reemplazar = (guardada: ConsultaGuardada) => setLista((l) => ordenar([...(l ?? []).filter((c) => c.id !== guardada.id), guardada]));

  const confirmarNombre = async () => {
    if (ocupado || !dialogo || dialogo.modo === "borrar") return;
    const limpio = nombre.trim();
    if (!limpio) {
      setError(SIN_NOMBRE);
      return;
    }
    setOcupado(true);
    setError("");
    try {
      if (dialogo.modo === "renombrar") {
        const c = dialogo.consulta;
        reemplazar(await repo.actualizar(c.id, { nombre: limpio, filtros: c.filtros, campos: c.campos }));
        avisar("Consulta renombrada.");
      } else {
        // Con el mismo nombre se actualiza la propia; con otro, o desde una del sistema, se crea una nueva.
        const actualiza = elegida?.tipo === "Propia" && elegida.nombre.toLocaleLowerCase("es") === limpio.toLocaleLowerCase("es");
        const datos = { nombre: limpio, ...actual };
        const guardada = actualiza ? await repo.actualizar(elegida.id, datos) : await repo.crear(datos);
        reemplazar(guardada);
        setTipo("Propia");
        onElegir(guardada.id);
        avisar(actualiza ? "Cambios guardados." : "Consulta guardada en Mis consultas.");
      }
      cerrar();
    } catch (e) {
      setError(mensajeDe(e, "No se pudo guardar la consulta. Intenta de nuevo."));
    } finally {
      setOcupado(false);
    }
  };

  const confirmarBorrado = async () => {
    if (ocupado || dialogo?.modo !== "borrar") return;
    const c = dialogo.consulta;
    setOcupado(true);
    try {
      await repo.borrar(c.id);
      setLista((l) => (l ?? []).filter((x) => x.id !== c.id));
      if (elegidaId === c.id) onElegir("");
      avisar("Consulta borrada.");
      cerrar();
    } catch (e) {
      setError(mensajeDe(e, "No se pudo borrar la consulta. Intenta de nuevo."));
    } finally {
      setOcupado(false);
    }
  };

  const delSistema = elegida?.tipo === "Sistema";
  // Lo que se refiere a la consulta abierta solo se ofrece si el combo la está mostrando.
  const aLaVista = elegida?.tipo === tipo ? elegida : null;
  const propia = aLaVista?.tipo === "Propia" && !aLaVista.soloLectura ? aLaVista : null;
  const titulo = dialogo?.modo === "renombrar" ? "Renombrar consulta" : delSistema ? "Guardar como propia" : "Guardar consulta";
  const ayuda =
    dialogo?.modo !== "guardar"
      ? undefined
      : delSistema
        ? `«${elegida.nombre}» es del sistema y no se modifica. Se guardará una copia tuya.`
        : elegida
          ? `Con el mismo nombre se actualiza «${elegida.nombre}»; con otro se crea una consulta nueva.`
          : "Se guardan los filtros y los datos marcados.";

  return (
    <>
      <div className="flex flex-col gap-2">
        <div className="flex flex-wrap items-end gap-3">
          <SelectorSegmentado<Tipo>
            etiqueta="Tipo de consulta"
            valor={tipo}
            onCambio={setTipo}
            opciones={[
              { valor: "Sistema", label: "Sistema" },
              { valor: "Propia", label: "Propia" },
            ]}
          />
          <div className="flex min-w-[16rem] flex-col gap-1">
            <span className={WIZARD_LABEL}>Consulta</span>
            <SearchableSelect
              label="Consulta"
              hideLabel
              placeholder="Elige una consulta"
              noResultsLabel={tipo === "Propia" ? "Aún no tienes consultas guardadas" : "Sin coincidencias"}
              disabled={lista === null}
              options={(lista ?? []).filter((c) => c.tipo === tipo).map((c) => ({ value: c.id, label: c.nombre }))}
              value={aLaVista?.id ?? ""}
              onChange={(id) => {
                const consulta = lista?.find((c) => c.id === id);
                if (consulta) abrir(consulta);
              }}
            />
          </div>
          {propia ? (
            <div className="ml-auto">
              <AccionesFila
                ariaLabel={`Acciones de la consulta ${propia.nombre}`}
                items={[
                  { key: "renombrar", label: "Renombrar", onSelect: () => mostrar({ modo: "renombrar", consulta: propia }, propia.nombre) },
                  { key: "borrar", label: "Borrar", tone: "danger", onSelect: () => mostrar({ modo: "borrar", consulta: propia }) },
                ]}
              />
            </div>
          ) : null}
        </div>
        {falloLista ? (
          <div className="flex w-full flex-wrap items-center gap-3">
            <InlineAlert tone="error">No se pudieron cargar tus consultas guardadas.</InlineAlert>
            <Button variant="ghost" size="sm" onClick={() => setIntento((n) => n + 1)}>
              Reintentar
            </Button>
          </div>
        ) : null}
      </div>

      {children}

      <div className="flex flex-col gap-2">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div className="flex flex-wrap items-center gap-3">{resumen}</div>
          <div className="ml-auto flex flex-wrap items-center justify-end gap-3 [&_[aria-haspopup=dialog]]:min-h-11">
            {herramientas}
            <div className="flex flex-wrap items-center gap-3 sm:border-l sm:border-[color:var(--di-border)] sm:pl-4">
              <Button
                variant="secondary"
                disabled={!puedeGuardar}
                onClick={() => mostrar({ modo: "guardar" }, elegida?.tipo === "Propia" ? elegida.nombre : "")}
              >
                {delSistema ? "Guardar como propia" : "Guardar consulta"}
              </Button>
              {propia ? (
                <Button variant="secondary" onClick={() => setProgramando(propia)}>
                  Programar envío
                </Button>
              ) : null}
            </div>
          </div>
        </div>
        {nota ? (
          <p id={nota.id} className="text-right text-sm text-[color:var(--di-text-secondary)]">
            {nota.texto}
          </p>
        ) : null}
        {aLaVista?.tipo === "Sistema" ? <p className="text-right text-sm text-[color:var(--di-text-secondary)]">{PRIMERO_GUARDAR}</p> : null}
      </div>

      <Modal
        open={dialogo?.modo === "guardar" || dialogo?.modo === "renombrar"}
        title={titulo}
        description={ayuda}
        size="sm"
        busy={ocupado}
        onClose={cerrar}
        footer={
          <div className="flex justify-end gap-2">
            <Button variant="secondary" onClick={cerrar} disabled={ocupado}>
              Cancelar
            </Button>
            <Button onClick={confirmarNombre} disabled={ocupado}>
              Guardar
            </Button>
          </div>
        }
      >
        <form
          className="flex flex-col gap-1"
          noValidate
          onSubmit={(e) => {
            e.preventDefault();
            void confirmarNombre();
          }}
        >
          <label htmlFor={`${base}-nombre`} className={WIZARD_LABEL}>
            Nombre
          </label>
          <input
            id={`${base}-nombre`}
            className={WIZARD_INPUT}
            value={nombre}
            maxLength={80}
            aria-invalid={error ? true : undefined}
            aria-describedby={`${base}-aviso${error ? ` ${base}-error` : ""}`}
            onChange={(e) => {
              setNombre(e.target.value);
              setError("");
            }}
          />
          <p id={`${base}-aviso`} className="text-xs text-[color:var(--di-text-tertiary)]">
            No escribas datos personales en el nombre.
          </p>
          {error ? (
            <p id={`${base}-error`} role="alert" className="text-sm font-semibold text-[color:var(--kit-rojo)]">
              {error}
            </p>
          ) : null}
          {ocupado ? <VehicleLoader label="Guardando…" /> : null}
        </form>
      </Modal>

      <Modal
        open={dialogo?.modo === "borrar"}
        title="Borrar consulta"
        size="sm"
        busy={ocupado}
        onClose={cerrar}
        footer={
          <div className="flex justify-end gap-2">
            <Button variant="secondary" onClick={cerrar} disabled={ocupado}>
              Cancelar
            </Button>
            <Button variant="alerta" onClick={confirmarBorrado} disabled={ocupado}>
              Borrar
            </Button>
          </div>
        }
      >
        {dialogo?.modo === "borrar" ? (
          <p className="text-sm text-[color:var(--di-text-secondary)]">«{dialogo.consulta.nombre}» saldrá de Mis consultas y, si tiene un envío programado, este se detiene. Esta acción no se puede deshacer.</p>
        ) : null}
        {error ? <InlineAlert tone="error">{error}</InlineAlert> : null}
        {ocupado ? <VehicleLoader label="Borrando…" /> : null}
      </Modal>

      {programando ? <ProgramarEnvio consulta={programando} superAdmin={superAdmin} repo={envios} onCerrar={() => setProgramando(null)} /> : null}
    </>
  );
}
