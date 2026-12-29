"use client";

import { useEffect, useId, useRef, useState, type ReactNode, type RefObject } from "react";
import { CHIPS_FILTRO_FILA_CLS, ChipFiltro } from "@flit/ui/ChipsFiltro";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { iconoComo } from "@flit/ui/iconoComo";
import { AYUDA_CLS, BOTON_SECUNDARIO_CLS, CAMPO_CLS, ETIQUETA_CLS } from "@/components/configuracion/estilos";
import { nombreFuente, type Fuente } from "@/lib/configuracion";
import type { FilaVehiculo, Grilla } from "@/lib/tablero/api";
import {
  DICTAMENES_FILTRO,
  FILTROS_TRAMITE,
  contarCambioPropietario,
  fuentesFiltrables,
  hayDatoCambioPropietario,
  hayDatoSecretaria,
  hayDatoTramite,
  hayVeredictos,
  opcionesEstado,
  opcionesEstadoSaneamiento,
  opcionesSecretaria,
  type DictamenFiltro,
  type EstadoFiltro,
  type EstadoSaneamientoFiltro,
  type FiltroSaneamiento,
  type FiltroTramite,
  type FiltrosGrilla as ValorFiltros,
} from "@/lib/tablero/filtrosTablero";
import { BuscadorGrilla } from "./BuscadorGrilla";

/** Select de la barra densa: 36 px de alto (T6), el resto del campo del kit. 16 px bajo 640 para que iOS no haga zoom. */
const SELECT_CLS = CAMPO_CLS.replace(/\bh-11\b/, "h-9").replace(/\btext-base\b/, "text-base sm:text-sm");
/** Control de la barra: ancho propio en escritorio y fila completa en celular (spec-ui §6.6). */
const CONTROL_CLS = "flex min-w-[11rem] flex-col gap-1 max-sm:w-full";
/** Secretaría: más angosta que el resto para que el multiselect y «Limpiar filtros» queden en la misma fila. */
const SECRETARIA_CLS = "flex w-40 shrink-0 flex-col gap-1 max-sm:w-full";
const MULTI_CLS = "flex w-44 shrink-0 flex-col gap-1 max-sm:w-full";
/** «Limpiar filtros»: botón fantasma pequeño (Button ghost sm del kit) con el foco de la app. */
const LIMPIAR_CLS =
  "inline-flex min-h-9 items-center rounded-full px-3 text-sm font-semibold text-[color:var(--di-action)] hover:bg-[var(--kit-hover)] " +
  "disabled:cursor-default disabled:opacity-55 disabled:hover:bg-transparent focus-visible:outline-2 focus-visible:outline-offset-2 " +
  "focus-visible:outline-[var(--di-action)] max-sm:w-full max-sm:justify-center";

export interface FiltrosGrillaProps {
  /** Campo del buscador: quien pinta la barra le devuelve el foco tras «Limpiar filtros» del vacío (CR-3, spec-ui §6.6). */
  buscadorRef?: RefObject<HTMLInputElement | null>;
  grilla: Pick<Grilla, "columnas">;
  /** Todas las filas de la grilla (las opciones y conteos salen de ellas, no de las filtradas). */
  vehiculos: readonly FilaVehiculo[];
  valor: ValorFiltros;
  onCambiar: (valor: ValorFiltros) => void;
  /** Limpia la barra y lo que controla quien la pinta (tarjeta-filtro, chips de saneamiento). */
  onLimpiar: () => void;
  /** Hay algún filtro activo, también fuera de la barra (tarjeta-filtro o saneamiento): habilita «Limpiar filtros». */
  hayActivos: boolean;
  /** Controles extra al final de la barra, antes de «Limpiar filtros». */
  extra?: ReactNode;
  /**
   * «Con / Sin saneamiento». Va en el multiselect junto con trámite. «Sin» oculta el select de estado.
   * Elegir una opción no cambia el contrato: el padre sigue guardando `?saneamiento=`.
   */
  filtroSaneamiento?: FiltroSaneamiento | null;
  onFiltroSaneamiento?: (filtro: FiltroSaneamiento | null) => void;
  /** Contador «Mostrando N de M», a la derecha (aria-live). */
  resumen: ReactNode;
}

/**
 * Barra de filtros de la grilla del lote (HU #14584, spec-ui §6.6), la misma en el tablero de la compañía y en el backoffice:
 * búsqueda por placa o VIN, Fuente y, solo con una fuente elegida, Estado (los presentes, con conteo), Dictamen (si alguna
 * fila trae veredicto), Secretaría y trámite (si la fila trae el dato), el estado del saneamiento (si hay alguno activo y el
 * chip no es «Sin saneamiento»), el chip «Cambio de propietario (n)» y «Limpiar filtros», siempre visible y deshabilitado
 * sin filtros, que devuelve el foco al buscador. Filtra en memoria, sin parámetros nuevos en la API (contrato §2) y sin
 * escribir en la URL (SP-21).
 */
export function FiltrosGrilla({
  grilla,
  vehiculos,
  valor,
  onCambiar,
  onLimpiar,
  hayActivos,
  extra,
  resumen,
  buscadorRef,
  filtroSaneamiento = null,
  onFiltroSaneamiento,
}: FiltrosGrillaProps) {
  const id = useId();
  const propio = useRef<HTMLInputElement>(null);
  const buscador = buscadorRef ?? propio;
  const fuentes = fuentesFiltrables(grilla.columnas);
  const estados = valor.fuente ? opcionesEstado(vehiculos, valor.fuente) : [];
  const conDictamen = hayVeredictos(vehiculos);
  const conCambio = hayDatoCambioPropietario(vehiculos);
  const cambios = contarCambioPropietario(vehiculos);
  const secretarias = hayDatoSecretaria(vehiculos) ? opcionesSecretaria(vehiculos) : [];
  const conTramite = hayDatoTramite(vehiculos);
  const estadosSaneamiento = filtroSaneamiento === "sin" ? [] : opcionesEstadoSaneamiento(vehiculos);

  const limpiar = () => {
    onLimpiar();
    buscador.current?.focus();
  };

  return (
    <div className="flex flex-wrap items-end justify-between gap-3">
      <div className="flex flex-wrap items-end gap-3">
        <BuscadorGrilla ref={buscador} valor={valor.busqueda} onCambiar={(busqueda) => onCambiar({ ...valor, busqueda })} />
        <div className={CONTROL_CLS}>
          <label htmlFor={`${id}-fuente`} className={ETIQUETA_CLS}>
            Fuente
          </label>
          <select
            id={`${id}-fuente`}
            value={valor.fuente ?? ""}
            onChange={(e) => onCambiar({ ...valor, fuente: (e.target.value || null) as Fuente | null, estado: null })}
            className={SELECT_CLS}
          >
            <option value="">Todas</option>
            {fuentes.map((f) => (
              <option key={f} value={f}>
                {nombreFuente(f)}
              </option>
            ))}
          </select>
        </div>
        {valor.fuente && (
          <div className={CONTROL_CLS}>
            <label htmlFor={`${id}-estado`} className={ETIQUETA_CLS}>
              Estado
            </label>
            <select
              id={`${id}-estado`}
              value={valor.estado ?? ""}
              onChange={(e) => onCambiar({ ...valor, estado: (e.target.value || null) as EstadoFiltro | null })}
              className={SELECT_CLS}
            >
              <option value="">Todos</option>
              {estados.map((o) => (
                <option key={o.estado} value={o.estado}>
                  {`${o.etiqueta} (${o.cantidad})`}
                </option>
              ))}
            </select>
          </div>
        )}
        {conDictamen && (
          <div className={CONTROL_CLS}>
            <label htmlFor={`${id}-dictamen`} className={ETIQUETA_CLS}>
              Dictamen
            </label>
            <select
              id={`${id}-dictamen`}
              value={valor.dictamen ?? ""}
              onChange={(e) => onCambiar({ ...valor, dictamen: (e.target.value || null) as DictamenFiltro | null })}
              className={SELECT_CLS}
            >
              <option value="">Todos</option>
              {DICTAMENES_FILTRO.map((d) => (
                <option key={d.valor} value={d.valor}>
                  {d.etiqueta}
                </option>
              ))}
            </select>
          </div>
        )}
        {secretarias.length > 0 && (
          <div className={SECRETARIA_CLS}>
            <label htmlFor={`${id}-secretaria`} className={ETIQUETA_CLS}>
              Secretaría
            </label>
            <select
              id={`${id}-secretaria`}
              value={valor.secretaria ?? ""}
              title={secretarias.find((o) => o.valor === valor.secretaria)?.etiqueta ?? "Todas"}
              onChange={(e) => onCambiar({ ...valor, secretaria: e.target.value || null })}
              className={`${SELECT_CLS} w-full`}
            >
              <option value="">Todas</option>
              {secretarias.map((o) => (
                <option key={o.valor} value={o.valor}>
                  {o.etiqueta}
                </option>
              ))}
            </select>
          </div>
        )}
        {estadosSaneamiento.length > 0 && (
          <div className={CONTROL_CLS}>
            <label htmlFor={`${id}-saneamiento`} className={ETIQUETA_CLS}>
              Estado del saneamiento
            </label>
            <select
              id={`${id}-saneamiento`}
              value={valor.estadoSaneamiento ?? ""}
              onChange={(e) => onCambiar({ ...valor, estadoSaneamiento: (e.target.value || null) as EstadoSaneamientoFiltro | null })}
              className={SELECT_CLS}
            >
              <option value="">Todos</option>
              {estadosSaneamiento.map((o) => (
                <option key={o.estado} value={o.estado}>
                  {`${o.etiqueta} (${o.cantidad})`}
                </option>
              ))}
            </select>
          </div>
        )}
        {(conTramite || onFiltroSaneamiento) && (
          <MultiFiltros
            tramite={conTramite ? valor.tramite : null}
            saneamiento={onFiltroSaneamiento ? filtroSaneamiento : null}
            onTramite={conTramite ? (tramite) => onCambiar({ ...valor, tramite }) : undefined}
            onSaneamiento={onFiltroSaneamiento}
          />
        )}
        <button type="button" onClick={limpiar} disabled={!hayActivos} className={LIMPIAR_CLS}>
          Limpiar filtros
        </button>
        {(conCambio || extra) && (
          <div className={CHIPS_FILTRO_FILA_CLS}>
            {conCambio && (
              <ChipFiltro
                etiqueta={`Cambio de propietario (${cambios})`}
                activo={valor.cambioPropietario}
                onClick={() => onCambiar({ ...valor, cambioPropietario: !valor.cambioPropietario })}
              />
            )}
            {extra}
          </div>
        )}
      </div>
      <p aria-live="polite" aria-atomic="true" className={AYUDA_CLS}>
        {resumen}
      </p>
    </div>
  );
}

type ClavePar = "con" | "sin";

/** Trámite y saneamiento en un solo listado: dentro de cada par, con y sin se excluyen. */
function MultiFiltros({
  tramite,
  saneamiento,
  onTramite,
  onSaneamiento,
}: {
  tramite: FiltroTramite | null;
  saneamiento: FiltroSaneamiento | null;
  onTramite?: (valor: FiltroTramite | null) => void;
  onSaneamiento?: (valor: FiltroSaneamiento | null) => void;
}) {
  const id = useId();
  const raiz = useRef<HTMLDivElement>(null);
  const [abierto, setAbierto] = useState(false);
  const opciones = [
    ...(onTramite ? FILTROS_TRAMITE.map((f) => ({ grupo: "tramite" as const, clave: f.clave, etiqueta: f.etiqueta })) : []),
    ...(onSaneamiento ? [{ grupo: "saneamiento" as const, clave: "con" as const, etiqueta: "Con saneamiento" }, { grupo: "saneamiento" as const, clave: "sin" as const, etiqueta: "Sin saneamiento" }] : []),
  ];
  const etiqueta = onTramite && onSaneamiento ? "Trámite y saneamiento" : onTramite ? "Trámite" : "Saneamiento";
  const elegidos = [
    tramite === "con" ? "Con trámite" : tramite === "sin" ? "Sin trámite" : null,
    saneamiento === "con" ? "Con saneamiento" : saneamiento === "sin" ? "Sin saneamiento" : null,
  ].filter((t): t is string => t != null);
  const texto = elegidos.length > 0 ? elegidos.join(", ") : "Todos";
  const activo = (grupo: "tramite" | "saneamiento", clave: ClavePar) => (grupo === "tramite" ? tramite === clave : saneamiento === clave);

  useEffect(() => {
    if (!abierto) return;
    const cerrar = (e: MouseEvent) => {
      if (!raiz.current?.contains(e.target as Node)) setAbierto(false);
    };
    const tecla = (e: KeyboardEvent) => {
      if (e.key === "Escape") setAbierto(false);
    };
    document.addEventListener("mousedown", cerrar);
    document.addEventListener("keydown", tecla);
    return () => {
      document.removeEventListener("mousedown", cerrar);
      document.removeEventListener("keydown", tecla);
    };
  }, [abierto]);

  const alternar = (grupo: "tramite" | "saneamiento", clave: ClavePar) => {
    if (grupo === "tramite") onTramite?.(tramite === clave ? null : clave);
    else onSaneamiento?.(saneamiento === clave ? null : clave);
  };

  return (
    <div ref={raiz} className={`${MULTI_CLS} relative`}>
      <span id={`${id}-etiq`} className={ETIQUETA_CLS}>
        {etiqueta}
      </span>
      <button
        type="button"
        aria-haspopup="listbox"
        aria-expanded={abierto}
        aria-controls={`${id}-lista`}
        aria-labelledby={`${id}-etiq`}
        onClick={() => setAbierto((v) => !v)}
        className={`${SELECT_CLS} flex w-full items-center justify-between gap-2 text-left`}
      >
        <span className="truncate">{texto}</span>
      </button>
      {abierto && (
        <ul id={`${id}-lista`} role="listbox" aria-labelledby={`${id}-etiq`} aria-multiselectable="true" className="absolute left-0 top-full z-20 mt-1 w-full rounded-lg border border-border bg-card py-1 shadow-[var(--shadow-card)]">
          {opciones.map((o) => {
            const marcado = activo(o.grupo, o.clave);
            return (
            <li key={`${o.grupo}-${o.clave}`}>
              <button
                type="button"
                role="option"
                aria-selected={marcado}
                onClick={() => alternar(o.grupo, o.clave)}
                className={`flex w-full items-center px-3 py-1.5 text-left text-sm hover:bg-[var(--kit-hover)] ${marcado ? "font-semibold" : ""}`}
              >
                {o.etiqueta}
              </button>
            </li>
            );
          })}
        </ul>
      )}
    </div>
  );
}

const IconoBuscar = iconoComo("buscar");

/** Vacío por filtro (spec-ui §6.6): «Ningún vehículo coincide» con «Limpiar filtros» (texto unificado). */
export function VacioFiltros({ onLimpiar, mensaje = "Prueba con otra placa o VIN, o quita alguno de los filtros." }: { onLimpiar: () => void; mensaje?: string }) {
  return (
    <EstadoVacio
      anunciar
      nivelTitulo={3}
      icono={<IconoBuscar className="h-7 w-7" aria-hidden="true" strokeWidth={1.5} />}
      titulo="Ningún vehículo coincide"
      mensaje={mensaje}
      acciones={[
        <button key="limpiar" type="button" onClick={onLimpiar} className={BOTON_SECUNDARIO_CLS}>
          Limpiar filtros
        </button>,
      ]}
    />
  );
}
