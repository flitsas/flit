"use client";

import { useCallback, useEffect, useId, useMemo, useRef, useState, type ReactNode } from "react";
import { Button } from "@flit/ui/Button";
import { useToast } from "@/components/admin/Toast";
import { UiStateBoundary } from "@/components/admin/UiStateBoundary";
import { HINT_CLS } from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import { RotuloMovil } from "@/components/admin/transit-offices/tarifario/columnas-tarifario";
import { DataTable, type DataTableColumn } from "@/components/atom/DataTable";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { EncabezadoFiltrable, TablaFiltrosVacio } from "@/components/atom/TablaFiltrosBar";
import { usePaginacion } from "@/components/atom/usePaginacion";
import { filtrarFilas, type AccesoresFiltro, type ColumnaFiltro } from "@/lib/tablas/filtrar-filas";
import { useTablaFiltros } from "@/lib/tablas/useTablaFiltros";
import { BarraCambios, type AvisoBarra } from "./BarraCambios";
import { CeldaMonto } from "./CeldaMonto";
import { SalirSinGuardarModal } from "./SalirSinGuardarModal";
import { plural, type AvisoError } from "./textos";
import { useLectura } from "./useLectura";
import { useMontosEditables, type CambioMonto, type Conciliacion, type FilaMonto } from "./useMontosEditables";

export interface EstadoEdicion {
  /** Filas con cambios, incluidas las que tienen un valor por corregir. */
  cambios: readonly { clave: string; retira: boolean }[];
  guardando: boolean;
  /** Se está guardando o recargando. */
  ocupado: boolean;
}
export const SIN_EDICION: EstadoEdicion = { cambios: [], guardando: false, ocupado: false };

export interface ColumnaMontos<F> {
  id: string;
  encabezado: string;
  /** Texto por el que se filtra. */
  texto: (fila: F) => string;
  /** Contenido de la celda; por defecto, el texto. */
  celda?: (fila: F) => ReactNode;
  filtro: "texto" | "seleccion";
}

export interface TextosEditor {
  ariaLabel: string;
  leyenda: string;
  exito: string;
  errorLectura: (err: unknown) => AvisoError;
  errorGuardado: (err: unknown) => AvisoError;
}

const VALOR = "valor";
const ENCABEZADO_VALOR = "Valor (pesos)";
const FALLO_RECARGA = "No se pudieron recargar los valores. Inténtalo de nuevo.";

const estadoValor = (f: FilaMonto) => (f.guardado === null ? "Sin valor" : f.guardado === 0 ? "Sin costo" : "Con valor");

function describirConciliacion({ choques, descartados, quedan }: Conciliacion): string {
  const partes = ["Datos actualizados."];
  if (choques > 0) {
    partes.push(
      `${choques} ${plural(choques, "valor cambió", "valores cambiaron")} mientras editabas. ${plural(choques, "Revísalo", "Revísalos")} antes de guardar.`,
    );
  } else {
    partes.push(quedan > 0 ? "Tus cambios siguen sin guardar." : "No quedan cambios por guardar.");
  }
  if (descartados.length > 0) {
    partes.push(`Se descartaron los cambios de ${descartados.join("; ")}, porque ya no se pueden editar.`);
  }
  return partes.join(" ");
}

type AvisoGuardado = ({ tipo: "servidor" } & AvisoError) | { tipo: "invalidas"; filtrosQuitados: boolean };

/**
 * Tabla de montos de un año con guardado único: lectura, borradores, filtros, conflicto y avisos (spec #15299 §3).
 * Quien lo usa le da `key={anio}`: así no hereda nada del año anterior. `leer`, `guardar` y `filasDe` deben ser estables.
 */
export function EditorMontos<D, F extends FilaMonto>({
  leer,
  guardar: escribir,
  filasDe,
  columnas,
  minimo,
  maximoCambios,
  clavePaginacion,
  minWidth,
  textos,
  aviso,
  vacio,
  visible,
  version,
  onEstado,
  onGuardado,
  onReleerAnios,
  onEnfocarTitulo,
}: {
  leer: (signal: AbortSignal) => Promise<D>;
  guardar: (cambios: CambioMonto<F>[]) => Promise<D>;
  filasDe: (datos: D) => F[];
  /** En orden; `"valor"` marca dónde va el campo. La primera es el título de la tarjeta. */
  columnas: readonly (ColumnaMontos<F> | typeof VALOR)[];
  minimo: 0 | 1;
  maximoCambios?: number;
  clavePaginacion: string;
  minWidth: number;
  textos: TextosEditor;
  /** Aviso sobre la tabla, según los datos guardados. */
  aviso: (datos: D, filas: F[]) => ReactNode;
  /** Lo que se muestra cuando no hay ninguna fila. */
  vacio: (datos: D) => { mensaje: string; accion?: ReactNode };
  /** La pestaña está a la vista. */
  visible: boolean;
  /** Al cambiar, relee los datos sin cargador y conserva los borradores. */
  version?: number;
  onEstado: (estado: EstadoEdicion) => void;
  onGuardado?: () => void;
  onReleerAnios: () => void;
  onEnfocarTitulo: () => void;
}) {
  const id = useId();
  const { show } = useToast();
  const montos = useMontosEditables(filasDe, minimo);
  const { datos, filas, cambios, invalidas, leidos } = montos;
  const [avisoGuardado, setAvisoGuardado] = useState<AvisoGuardado | null>(null);
  const [guardando, setGuardando] = useState(false);
  const [descartando, setDescartando] = useState(false);
  /** Elemento que recibe el foco tras el render que lo pide. */
  const [foco, setFoco] = useState<{ id: string } | null>(null);
  const idPrincipal = `${id}-principal`;
  const idCampo = (clave: string) => `${id}-${clave}`;

  const lectura = useLectura(
    leer,
    useCallback(
      (d: D, pedida: boolean) => {
        leidos(d, pedida);
        // Con datos frescos ya no hace falta recargar.
        setAvisoGuardado((a) => (a?.tipo === "servidor" && a.recargar ? null : a));
      },
      [leidos],
    ),
    version,
  );

  const visibleRef = useRef(visible);
  useEffect(() => {
    visibleRef.current = visible;
  }, [visible]);

  useEffect(() => {
    const el = foco && document.getElementById(foco.id);
    el?.focus();
    // `focus` solo asegura el campo: su mensaje también debe verse.
    el?.closest("td")?.scrollIntoView?.({ block: "nearest" });
  }, [foco]);

  const { error: errorLectura, leido } = lectura;
  const { errorLectura: describirLectura } = textos;
  const avisoLectura = errorLectura && !leido ? describirLectura(errorLectura) : null;
  const releerAnios = avisoLectura?.releerAnios ?? false;
  const releerAniosRef = useRef(onReleerAnios);
  useEffect(() => {
    releerAniosRef.current = onReleerAnios;
  });
  useEffect(() => {
    if (releerAnios) releerAniosRef.current();
  }, [releerAnios]);

  const ocupado = guardando || lectura.recargando;
  const estado = useMemo<EstadoEdicion>(
    () => ({
      cambios: [
        ...cambios.map((c) => ({ clave: c.fila.clave, retira: c.valor === null })),
        ...invalidas.map((i) => ({ clave: i.fila.clave, retira: false })),
      ],
      guardando,
      ocupado,
    }),
    [cambios, invalidas, guardando, ocupado],
  );
  useEffect(() => onEstado(estado), [estado, onEstado]);
  useEffect(() => () => onEstado(SIN_EDICION), [onEstado]);

  // ── Filtros y página ─────────────────────────────────────────────────────
  const pg = usePaginacion(clavePaginacion);
  const { setPage } = pg;
  const definiciones = useMemo<ColumnaMontos<F>[]>(
    () => columnas.map((c) => (c === VALOR ? { id: VALOR, encabezado: ENCABEZADO_VALOR, texto: estadoValor, filtro: "seleccion" } : c)),
    [columnas],
  );
  const columnasFiltro = useMemo<ColumnaFiltro[]>(
    () =>
      definiciones.map((c) => {
        const valores =
          c.id === VALOR
            ? ["Con valor", ...(minimo === 0 ? ["Sin costo"] : []), "Sin valor"]
            : c.filtro === "seleccion"
              ? [...new Set(filas.map(c.texto))]
              : null;
        return { id: c.id, label: c.encabezado, tipo: c.filtro, opciones: valores?.map((v) => ({ value: v, label: v })) };
      }),
    [definiciones, filas, minimo],
  );
  const accesores = useMemo<AccesoresFiltro<F>>(
    () => ({ columnas: Object.fromEntries(definiciones.map((c) => [c.id, c.texto])) }),
    [definiciones],
  );
  const filtros = useTablaFiltros({ columnas: columnasFiltro, onCambio: useCallback(() => setPage(1), [setPage]) });
  const filtradas = useMemo(() => filtrarFilas(filas, filtros.condiciones, "", accesores), [filas, filtros.condiciones, accesores]);
  const enPagina = pg.paginar(filtradas);

  function limpiarFiltros() {
    filtros.limpiar();
    onEnfocarTitulo();
  }

  // ── Guardar, recargar y descartar ────────────────────────────────────────
  const cambiadas = new Set(estado.cambios.map((c) => c.clave));

  /** Lleva el foco al primer valor por corregir. Devuelve si tuvo que quitar los filtros. */
  function irAInvalida(): boolean {
    const primera = invalidas[0]?.fila;
    if (!primera) return false;
    const oculta = !filtradas.includes(primera);
    if (oculta) filtros.limpiar();
    setPage(Math.floor((oculta ? filas : filtradas).indexOf(primera) / pg.pageSize) + 1);
    setFoco({ id: idCampo(primera.clave) });
    return oculta;
  }

  function corregir() {
    const quitados = irAInvalida();
    setAvisoGuardado((a) => ({
      tipo: "invalidas",
      filtrosQuitados: quitados || (a?.tipo === "invalidas" && a.filtrosQuitados),
    }));
  }

  async function guardar() {
    if (ocupado) return;
    setAvisoGuardado(null);
    montos.olvidarConciliacion();
    if (invalidas.length > 0) {
      montos.marcarInvalidas();
      return corregir();
    }
    if (maximoCambios !== undefined && cambios.length > maximoCambios) {
      return setAvisoGuardado({
        tipo: "servidor",
        texto: `Guarda máximo ${maximoCambios} cambios a la vez. Tienes ${cambios.length}.`,
      });
    }
    const atrasados = lectura.interrumpir();
    setGuardando(true);
    try {
      montos.guardados(await escribir(cambios));
      show(textos.exito);
      onGuardado?.();
    } catch (err) {
      const fallo = textos.errorGuardado(err);
      setAvisoGuardado({ tipo: "servidor", ...fallo });
      if (!visibleRef.current) show(fallo.texto, "error");
      if (fallo.releerAnios) onReleerAnios();
      if (atrasados) lectura.recargar();
    } finally {
      setGuardando(false);
    }
  }

  function descartar() {
    setDescartando(false);
    montos.descartar();
    setAvisoGuardado((a) => (a?.tipo === "servidor" && a.recargar ? a : null));
    setFoco({ id: idPrincipal });
  }

  function avisoDeBarra(): AvisoBarra | null {
    if (errorLectura && lectura.falloPedido) return { tono: "error", texto: FALLO_RECARGA };
    if (avisoGuardado?.tipo === "servidor") return { tono: "error", texto: avisoGuardado.texto, nota: avisoGuardado.nota };
    if (avisoGuardado && invalidas.length > 0) {
      const n = invalidas.length;
      return {
        tono: "error",
        texto: `Hay ${n} ${plural(n, "valor", "valores")} por corregir. No se guardó ningún cambio.`,
        nota: avisoGuardado.filtrosQuitados ? "Se quitaron los filtros para mostrarlo." : undefined,
        irSiguiente: true,
      };
    }
    return montos.conciliacion && { tono: "info", texto: describirConciliacion(montos.conciliacion) };
  }

  // ── Pantalla ─────────────────────────────────────────────────────────────
  const columnasTabla: DataTableColumn<F>[] = definiciones.map((c, i) => ({
    key: c.id,
    header: (
      // La tarjeta oculta la cabecera a la vista: sin esto quedarían paradas de Tab invisibles.
      <EncabezadoFiltrable className="max-lg:hidden" filtros={filtros} columnaId={c.id}>
        {c.encabezado}
      </EncabezadoFiltrable>
    ),
    render: (f) => (
      <>
        {i > 0 && <RotuloMovil>{c.encabezado}</RotuloMovil>}
        {c.id === VALOR ? (
          <CeldaMonto
            id={idCampo(f.clave)}
            fila={f}
            minimo={minimo}
            borrador={montos.borradorDe(f)}
            error={montos.errorDe(f)}
            cambiada={cambiadas.has(f.clave)}
            bloqueada={ocupado}
            onEscribir={(texto) => montos.escribir(f, texto)}
            onError={(mensaje) => montos.marcarError(f, mensaje)}
            onSalir={() => montos.alSalir(f)}
            onDeshacer={() => montos.deshacer(f)}
          />
        ) : (
          (c.celda ?? c.texto)(f)
        )}
      </>
    ),
    cellClassName:
      c.id === VALOR
        ? "max-lg:before:hidden max-lg:flex-col max-lg:items-stretch! max-lg:gap-1! max-lg:text-left!"
        : "max-lg:before:hidden",
  }));

  const sinFilas = datos !== null && filas.length === 0 ? vacio(datos) : null;

  // Si al releer desaparecen todas las filas, el control que tenía el foco se va con la tabla.
  const huboFilasRef = useRef(false);
  const enfocarTituloRef = useRef(onEnfocarTitulo);
  useEffect(() => {
    enfocarTituloRef.current = onEnfocarTitulo;
  });
  const hayFilas = filas.length > 0;
  useEffect(() => {
    if (!hayFilas && huboFilasRef.current && visibleRef.current && document.activeElement === document.body) {
      enfocarTituloRef.current();
    }
    huboFilasRef.current = hayFilas;
  }, [hayFilas]);

  const reintentar = () => {
    lectura.recargar();
    onEnfocarTitulo();
  };

  return (
    <>
      {/* Fuera de la tabla: también se ven cuando la relectura la deja sin filas o falla estando vacía. */}
      {sinFilas && montos.conciliacion && (
        <InlineAlert tone="info">{describirConciliacion(montos.conciliacion)}</InlineAlert>
      )}
      {datos !== null && errorLectura !== null && !lectura.falloPedido && (
        <InlineAlert
          tone="error"
          action={
            <Button variant="ghost" size="sm" onClick={reintentar}>
              Reintentar
            </Button>
          }
        >
          {FALLO_RECARGA}
        </InlineAlert>
      )}
      <UiStateBoundary
        status={sinFilas ? "empty" : lectura.status}
        emptyMessage={sinFilas?.mensaje}
        emptyCta={sinFilas?.accion}
        errorMessage={avisoLectura?.texto}
        onRetry={avisoLectura?.sinReintento ? undefined : reintentar}
      >
        {datos !== null && (
          <>
            <p className={HINT_CLS}>{textos.leyenda}</p>
            <BarraCambios
              recuento={{
                total: estado.cambios.length,
                retirados: estado.cambios.filter((c) => c.retira).length,
                fueraDeVista: cambiadas.size - enPagina.filter((f) => cambiadas.has(f.clave)).length,
              }}
              escribiendo={montos.escribiendo}
              guardando={guardando}
              recargando={lectura.recargando}
              debeRecargar={avisoGuardado?.tipo === "servidor" && avisoGuardado.recargar === true}
              aviso={avisoDeBarra()}
              idPrincipal={idPrincipal}
              onGuardar={() => void guardar()}
              onRecargar={() => lectura.recargar(true)}
              onDescartar={() => setDescartando(true)}
              onIrSiguiente={corregir}
            />
            {aviso(datos, filas)}
            {/* La barra fija no debe tapar el control que recibe el foco: su alto máximo es media pantalla en el celular. */}
            <div className="flex min-w-0 flex-col gap-4 max-lg:[&_:is(input,button,select)]:scroll-mt-[50dvh] lg:[&_:is(input,button,select)]:scroll-mt-48">
              {filtros.hayFiltros && (
                <div className="flex flex-wrap items-center gap-x-3 gap-y-2 text-sm font-medium text-[color:var(--di-text-primary)]">
                  <p aria-live="polite" aria-atomic="true">
                    {`Se muestran ${filtradas.length} de ${filas.length}.`}
                  </p>
                  <Button size="sm" variant="secondary" onClick={limpiarFiltros}>
                    Limpiar filtros
                  </Button>
                </div>
              )}
              <DataTable
                columns={columnasTabla}
                rows={enPagina}
                getRowKey={(f) => f.clave}
                minWidth={minWidth}
                ariaLabel={textos.ariaLabel}
                emptyContent={
                  // La celda mide lo que la tabla: el aviso se queda en la parte visible al desplazarla.
                  <div className="lg:sticky lg:left-0 lg:w-fit">
                    <TablaFiltrosVacio onLimpiar={limpiarFiltros} />
                  </div>
                }
                pagination={{
                  page: pg.page,
                  pageSize: pg.pageSize,
                  totalCount: filtradas.length,
                  onPageChange: pg.setPage,
                  onPageSizeChange: pg.setPageSize,
                }}
              />
            </div>
            {descartando && (
              <SalirSinGuardarModal
                motivo={{ tipo: "descartar" }}
                cambios={estado.cambios.length}
                onSeguir={() => setDescartando(false)}
                onDescartar={descartar}
              />
            )}
          </>
        )}
      </UiStateBoundary>
    </>
  );
}
