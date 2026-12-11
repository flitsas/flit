"use client";

import { useEffect, useId, useState, type ReactNode } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { Button } from "@flit/ui/Button";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { iconoComo } from "@flit/ui/iconoComo";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import { Pagination } from "@flit/ui/Pagination";
import {
  TABLA_MOVIL_CELL_CLS,
  TABLA_MOVIL_CELL_TITULO_CLS,
  TABLA_MOVIL_ROW_CLS,
  TABLA_MOVIL_TABLE_CLS,
  TABLA_MOVIL_TBODY_CLS,
  TABLA_MOVIL_THEAD_CLS,
} from "@flit/ui/table-styles";
import {
  BOTON_REINTENTAR_CLS,
  BOTON_SECUNDARIO_CLS,
  CABECERA_TABLA_CLS,
  CABECERA_TABLA_ESTILO,
  CAMPO_CLS,
  CAMPO_FECHA_CLS,
  CELDA_TABLA_CLS,
  CONTENEDOR_TABLA_CLS,
  ENLACE_ACCION_CLS,
  ETIQUETA_CLS,
  FILA_TABLA_CLS,
  FILA_TABLA_HOVER_CLS,
  FOCO_CLS,
  MARCA_CLS,
} from "@/components/comun/estilos";
import { CapaError } from "@/components/liquidaciones/CapaError";
import { IndicadoresSituacion, type CargaResumen } from "@/components/liquidaciones/IndicadoresSituacion";
import { Marca } from "@/components/liquidaciones/ChipEstado";
import { Monto } from "@/components/liquidaciones/TablaVigencias";
import { hrefConEmpresa } from "@/lib/empresaSeleccionada";
import { mensajeErrorFijo } from "@/lib/errores";
import { TOPE_REPROCESO, liquidarAhora, listarPlacas, reprocesarPlacas, resumenPlacas } from "@/lib/flota/api";
import {
  CAPAS,
  ERRORES_FLOTA,
  ORIGENES,
  PAGE_SIZE_MAXIMO,
  SITUACIONES_SIN_LIQUIDAR,
  TEXTO_ULTIMA_FALLIDA,
  chipSituacion,
  marcaEjecucion,
  nombreDepartamento,
  textoResultado,
} from "@/lib/flota/textos";
import type { CapaFallo, FiltroSituacion, FiltrosPlacas, Pagina, PlacaFlota, ResumenPlacas } from "@/lib/flota/tipos";
import { ERRORES_LIQUIDACIONES } from "@/lib/liquidaciones/estados";
import { formatoCifra, formatoFecha, normalizarPlaca } from "@/lib/liquidaciones/formato";

type Carga = { tipo: "cargando" } | { tipo: "error"; texto: string } | { tipo: "listo"; pagina: Pagina<PlacaFlota> };

const TAMANO = 20;
const CELDA_CLS = `${CELDA_TABLA_CLS} ${TABLA_MOVIL_CELL_CLS}`;
const IconoBuscar = iconoComo("buscar");
const IconoPlaca = iconoComo("placa");
const ERRORES = { ...ERRORES_LIQUIDACIONES, ...ERRORES_FLOTA };

const SITUACIONES_FILTRO: ReadonlySet<string> = new Set<FiltroSituacion>(["CON_DEUDA", "COACTIVO", "AL_DIA", "SIN_OBLIGACION", "SIN_INFORMACION", "NO_APLICA"]);

const entero = (v: string | null, d: number) => {
  const n = Number(v);
  return Number.isInteger(n) && n > 0 ? n : d;
};

function filtrosDeUrl(p: URLSearchParams, origen: FiltrosPlacas["origen"]): FiltrosPlacas {
  const capa = p.get("capa");
  const situacion = p.get("situacion");
  return {
    origen,
    capa: capa === "RUNT" || capa === "IMPUESTO" ? capa : null,
    desde: p.get("desde") ?? "",
    hasta: p.get("hasta") ?? "",
    placa: normalizarPlaca(p.get("placa") ?? ""),
    // 1.6.0: indicadores (?situacion=) y selector de departamento. Sin situación el backend excluye las NO_APLICA.
    situacion: situacion && SITUACIONES_FILTRO.has(situacion) ? (situacion as FiltroSituacion) : null,
    departamento: p.get("departamento") || null,
    page: entero(p.get("page"), 1),
    // El contrato admite pageSize hasta 100 (más responde 400): un valor mayor en la URL se pide como 100.
    pageSize: Math.min(entero(p.get("pageSize"), TAMANO), PAGE_SIZE_MAXIMO),
  };
}

interface Props {
  /** «todas» (TODAS) o «express» (POR PLACA: placas con al menos una ejecución express o «Liquidar ahora»). */
  origen: FiltrosPlacas["origen"];
  empresa: string | null;
  /** impuestos.liquidaciones.crear: «Liquidar ahora» por fila y «Reprocesar selección» (B5, B7). */
  puedeLiquidar: boolean;
}

/**
 * C2 (D4, D9): tabla por placa de las pestañas TODAS y POR PLACA. Una fila por placa con su última ejecución: placa
 * (enlace al detalle), origen, última ejecución, estado, capa y error amigable (C4), total, ejecuciones y acciones (Ver
 * detalle, «Liquidar ahora»). Casillas para «Reprocesar selección» (endpoint unificado, B5). Filtros en la URL. Cuatro
 * estados: cargando, error con Reintentar, vacío (sin datos o por filtro) y lleno con paginación.
 * 1.6.0: encima, los indicadores que filtran por situación (resumen con carga y error propios), el selector de
 * departamento y la columna «Situación» tras «Placa»; sin «Liquidar ahora» en SIN_COBERTURA ni NO_APLICA.
 */
export function TablaPlacas({ origen, empresa, puedeLiquidar }: Props) {
  const router = useRouter();
  const params = useSearchParams();
  const id = useId();
  const clave = `${origen}|${params.toString()}`;
  const filtros = filtrosDeUrl(params, origen);
  const [placaTexto, setPlacaTexto] = useState(filtros.placa ?? "");
  const [carga, setCarga] = useState<Carga>({ tipo: "cargando" });
  const [claveVista, setClaveVista] = useState(clave);
  const [intento, setIntento] = useState(0);
  const [elegidas, setElegidas] = useState<string[]>([]);
  const [aviso, setAviso] = useState<{ tono: "success" | "error" | "info"; texto: string } | null>(null);
  const [ocupado, setOcupado] = useState(false);
  // La compañía entra en la clave: al cambiarla, los indicadores vuelven a «cargando». El departamento va al final.
  const claveResumen = `${origen}|${empresa ?? ""}|${filtros.departamento ?? ""}`;
  const [resumen, setResumen] = useState<CargaResumen>({ tipo: "cargando" });
  const [claveResumenVista, setClaveResumenVista] = useState(claveResumen);
  const [intentoResumen, setIntentoResumen] = useState(0);
  const [departamentos, setDepartamentos] = useState<ResumenPlacas["departamentos"]>([]);

  if (clave !== claveVista) {
    setClaveVista(clave);
    setCarga({ tipo: "cargando" });
    setElegidas([]);
  }
  if (claveResumen !== claveResumenVista) {
    setClaveResumenVista(claveResumen);
    setResumen({ tipo: "cargando" });
  }

  useEffect(() => {
    const control = new AbortController();
    listarPlacas(filtrosDeUrl(new URLSearchParams(clave.slice(clave.indexOf("|") + 1)), origen), { empresa, signal: control.signal }).then(
      (pagina) => {
        if (!control.signal.aborted) setCarga({ tipo: "listo", pagina });
      },
      (e: unknown) => {
        if (!control.signal.aborted) setCarga({ tipo: "error", texto: mensajeErrorFijo(e, "Revisa tu conexión e intenta de nuevo.", ERRORES) });
      },
    );
    return () => control.abort();
  }, [clave, origen, empresa, intento]);

  // Después del listado: su efecto corre antes y la grilla no espera al resumen. Error propio con su Reintentar.
  useEffect(() => {
    const control = new AbortController();
    const departamento = claveResumen.slice(claveResumen.lastIndexOf("|") + 1) || null;
    resumenPlacas({ origen, departamento }, { empresa, signal: control.signal }).then(
      (r) => {
        if (control.signal.aborted) return;
        setResumen({ tipo: "listo", resumen: r });
        // El backend calcula la lista sin el filtro de departamento (sí con origen y compañía): manda la del último resumen.
        setDepartamentos(r.departamentos);
      },
      (e: unknown) => {
        if (!control.signal.aborted) setResumen({ tipo: "error", texto: mensajeErrorFijo(e, "Revisa tu conexión e intenta de nuevo.", ERRORES) });
      },
    );
    return () => control.abort();
  }, [claveResumen, origen, empresa, intentoResumen]);

  function aplicar(cambios: Record<string, string | number | null>) {
    const p = new URLSearchParams(params.toString());
    for (const [k, v] of Object.entries(cambios)) {
      if (v === null || v === "" || (k === "page" && v === 1) || (k === "pageSize" && v === TAMANO)) p.delete(k);
      else p.set(k, String(v));
    }
    if (!("page" in cambios)) p.delete("page");
    const q = p.toString();
    router.replace(q ? `/liquidaciones?${q}` : "/liquidaciones", { scroll: false });
  }

  async function liquidar(placa: string) {
    setAviso(null);
    try {
      await liquidarAhora(placa, { empresa });
      setAviso({ tono: "success", texto: "Liquidación iniciada" });
      setIntento((n) => n + 1);
      setIntentoResumen((n) => n + 1);
    } catch (e) {
      setAviso({ tono: "error", texto: mensajeErrorFijo(e, "No se pudo iniciar la liquidación. Intenta de nuevo.", ERRORES) });
    }
  }

  async function reprocesar() {
    if (elegidas.length === 0) return;
    if (elegidas.length > TOPE_REPROCESO) {
      setAviso({ tono: "error", texto: ERRORES_FLOTA.REPROCESO_TOPE });
      return;
    }
    setOcupado(true);
    setAviso(null);
    try {
      const r = await reprocesarPlacas(elegidas, { empresa });
      const partes = [`${formatoCifra(r.aceptadas)} ${r.aceptadas === 1 ? "placa enviada" : "placas enviadas"} a reproceso`];
      if (r.rechazadas.length > 0)
        partes.push(`${formatoCifra(r.rechazadas.length)} ${r.rechazadas.length === 1 ? "rechazada" : "rechazadas"} — ${r.rechazadas.map((x) => `${x.placa}: ${x.motivo}`).join(" ")}`);
      setAviso({ tono: r.rechazadas.length ? "info" : "success", texto: partes.join(" · ") });
      setElegidas([]);
      setIntento((n) => n + 1);
      setIntentoResumen((n) => n + 1);
    } catch (e) {
      setAviso({ tono: "error", texto: mensajeErrorFijo(e, "No se pudo reprocesar. Intenta de nuevo.", ERRORES) });
    } finally {
      setOcupado(false);
    }
  }

  const conFiltros = Boolean(filtros.capa || filtros.desde || filtros.hasta || filtros.placa || filtros.situacion || filtros.departamento);
  const limpiar = () => {
    setPlacaTexto("");
    aplicar({ capa: null, desde: null, hasta: null, placa: null, situacion: null, departamento: null });
  };
  const opcionesDepartamento: Array<{ codigo: string; nombre: string; placas: number | null }> =
    filtros.departamento && !departamentos.some((d) => d.codigo === filtros.departamento)
      ? [...departamentos, { codigo: filtros.departamento, nombre: filtros.departamento, placas: null }]
      : departamentos;

  let contenido: ReactNode;
  if (carga.tipo === "cargando") contenido = <VehicleLoader label="Cargando placas…" />;
  else if (carga.tipo === "error")
    contenido = (
      <InlineAlert
        tone="error"
        title="No se pudieron cargar las placas"
        action={
          <button
            type="button"
            onClick={() => {
              setCarga({ tipo: "cargando" });
              setIntento((n) => n + 1);
            }}
            className={BOTON_REINTENTAR_CLS}
          >
            Reintentar
          </button>
        }
      >
        {carga.texto}
      </InlineAlert>
    );
  else if (carga.pagina.items.length === 0)
    contenido = conFiltros ? (
      <EstadoVacio
        nivelTitulo={3}
        icono={<IconoBuscar className="h-7 w-7" aria-hidden="true" strokeWidth={1.5} />}
        titulo="Ninguna placa coincide con los filtros"
        mensaje="Prueba con otro rango o quita algún filtro."
        acciones={[
          <button key="limpiar" type="button" onClick={limpiar} className={BOTON_SECUNDARIO_CLS}>
            Limpiar filtros
          </button>,
        ]}
      />
    ) : (
      <EstadoVacio
        nivelTitulo={3}
        icono={<IconoPlaca className="h-7 w-7" aria-hidden="true" strokeWidth={1.5} />}
        titulo="Aún no hay placas liquidadas"
        mensaje={origen === "express" ? "Las placas liquidadas una a una aparecerán aquí." : "Liquida una placa o sube un archivo para empezar."}
      />
    );
  else {
    const { pagina } = carga;
    const columnas = [...(puedeLiquidar ? ["Seleccionar"] : []), "Placa", "Situación", "Origen", "Última ejecución", "Estado", "Capa · Error", "Total", "Ejecuciones", "Acciones"];
    contenido = (
      <div className="flex flex-col gap-3">
        <div className={CONTENEDOR_TABLA_CLS}>
          <table aria-label="Placas" className={`w-full min-w-[1100px] border-collapse text-sm ${TABLA_MOVIL_TABLE_CLS}`}>
            <thead className={TABLA_MOVIL_THEAD_CLS}>
              <tr>
                {columnas.map((t) => (
                  <th key={t} scope="col" className={`${CABECERA_TABLA_CLS} ${t === "Total" ? "text-right" : ""}`} style={CABECERA_TABLA_ESTILO}>
                    {t === "Seleccionar" ? <span className="sr-only">{t}</span> : t}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody className={TABLA_MOVIL_TBODY_CLS}>
              {pagina.items.map((f) => {
                const destino = hrefConEmpresa(`/liquidaciones/placas/${encodeURIComponent(f.placa)}`, empresa);
                const marca = f.estado ? marcaEjecucion({ estado: f.estado, parcial: f.parcial, resultadoStatus: f.resultadoStatus }) : null;
                const resultado = f.estado === "EXITOSO" ? textoResultado(f.resultadoStatus, f.statusMotivo) : null;
                const situacion = chipSituacion(f.situacion, f.situacionTotal);
                const liquidable = !(f.situacion && SITUACIONES_SIN_LIQUIDAR.has(f.situacion));
                return (
                  <tr key={f.placa} className={`${FILA_TABLA_CLS} ${FILA_TABLA_HOVER_CLS} ${TABLA_MOVIL_ROW_CLS}`}>
                    {puedeLiquidar ? (
                      <td data-label="Seleccionar" className={CELDA_CLS}>
                        <input
                          type="checkbox"
                          // SIN_COBERTURA y NO_APLICA no se reprocesan (las mismas que no tienen «Liquidar ahora»).
                          disabled={!liquidable}
                          aria-label={liquidable ? `Seleccionar ${f.placa}` : `No se puede reprocesar ${f.placa}: ${situacion?.texto ?? ""}`}
                          checked={liquidable && elegidas.includes(f.placa)}
                          onChange={(e) => setElegidas((a) => (e.target.checked ? [...a, f.placa] : a.filter((x) => x !== f.placa)))}
                          className={MARCA_CLS}
                        />
                      </td>
                    ) : null}
                    <td data-label="Placa" className={`${CELDA_CLS} ${TABLA_MOVIL_CELL_TITULO_CLS}`}>
                      <Link href={destino} className={`text-sm font-semibold uppercase tracking-[0.08em] text-[var(--flit-brand-ink)] underline-offset-4 hover:underline ${FOCO_CLS}`}>
                        {f.placa}
                      </Link>
                    </td>
                    <td data-label="Situación" className={CELDA_CLS}>
                      {situacion || f.ultimaFallida ? (
                        <span className="flex flex-col items-start gap-1">
                          {situacion ? <Marca tono={situacion.tono}>{situacion.texto}</Marca> : null}
                          {f.ultimaFallida ? <span className="text-muted-foreground">{TEXTO_ULTIMA_FALLIDA}</span> : null}
                        </span>
                      ) : null}
                    </td>
                    <td data-label="Origen" className={CELDA_CLS}>
                      {ORIGENES[f.origen] ?? f.origen}
                    </td>
                    <td data-label="Última ejecución" className={`${CELDA_CLS} whitespace-nowrap tabular-nums`}>
                      {f.ultimaEjecucion ? <time dateTime={f.ultimaEjecucion}>{formatoFecha(f.ultimaEjecucion)}</time> : "Sin ejecución"}
                    </td>
                    <td data-label="Estado" className={CELDA_CLS}>
                      {marca ? (
                        <span className="flex flex-col items-start gap-1">
                          <Marca tono={marca.tono}>{marca.texto}</Marca>
                          {resultado ? <span>{resultado}</span> : null}
                          {marca.aviso ? <span className="text-muted-foreground">{marca.aviso}</span> : null}
                        </span>
                      ) : (
                        "Sin ejecución"
                      )}
                    </td>
                    <td data-label="Capa · Error" className={CELDA_CLS}>
                      <CapaError fuente={f} />
                    </td>
                    <td data-label="Total" className={`${CELDA_CLS} text-right`}>
                      <Monto valor={f.total} />
                    </td>
                    <td data-label="Ejecuciones" className={`${CELDA_CLS} tabular-nums`}>
                      {`${formatoCifra(f.ejecuciones)} ${f.ejecuciones === 1 ? "ejecución" : "ejecuciones"}`}
                    </td>
                    <td data-label="Acciones" className={CELDA_CLS}>
                      <span className="flex flex-wrap items-center gap-2">
                        <Link href={destino} className={ENLACE_ACCION_CLS} aria-label={`Ver detalle de ${f.placa}`}>
                          Ver detalle
                        </Link>
                        {puedeLiquidar && liquidable ? (
                          <Button variant="secondary" size="sm" onClick={() => void liquidar(f.placa)} aria-label={`Liquidar ahora ${f.placa}`}>
                            Liquidar ahora
                          </Button>
                        ) : null}
                      </span>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
        <Pagination
          page={pagina.page}
          pageSize={pagina.pageSize}
          totalCount={pagina.total}
          onPageChange={(page) => aplicar({ page })}
          onPageSizeChange={(pageSize) => aplicar({ pageSize, page: 1 })}
          ariaLabel="Paginación de placas"
          noun="placas"
        />
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-4">
      <IndicadoresSituacion
        carga={resumen}
        activa={filtros.situacion ?? null}
        onElegir={(situacion) => aplicar({ situacion })}
        onReintentar={() => {
          setResumen({ tipo: "cargando" });
          setIntentoResumen((n) => n + 1);
        }}
      >
        <div className="flex flex-wrap items-end gap-3">
          <div className="flex flex-col gap-1">
            <label htmlFor={`${id}-departamento`} className={ETIQUETA_CLS}>
              Departamento
            </label>
            <select id={`${id}-departamento`} value={filtros.departamento ?? ""} onChange={(e) => aplicar({ departamento: e.target.value || null })} className={`${CAMPO_CLS} w-56`}>
              <option value="">Todos</option>
              {opcionesDepartamento.map((d) => (
                <option key={d.codigo} value={d.codigo}>
                  {d.placas === null ? nombreDepartamento(d.nombre) : `${nombreDepartamento(d.nombre)} (${formatoCifra(d.placas)})`}
                </option>
              ))}
            </select>
          </div>
          <div className="flex flex-col gap-1">
            <label htmlFor={`${id}-capa`} className={ETIQUETA_CLS}>
              Capa del error
            </label>
            <select id={`${id}-capa`} value={filtros.capa ?? ""} onChange={(e) => aplicar({ capa: (e.target.value || null) as CapaFallo | null })} className={`${CAMPO_CLS} w-48`}>
              <option value="">Todas las capas</option>
              {Object.entries(CAPAS).map(([v, t]) => (
                <option key={v} value={v}>
                  {t}
                </option>
              ))}
            </select>
          </div>
          <div className="flex flex-col gap-1">
            <label htmlFor={`${id}-desde`} className={ETIQUETA_CLS}>
              Desde
            </label>
            <input id={`${id}-desde`} type="date" value={filtros.desde} onChange={(e) => aplicar({ desde: e.target.value })} className={`${CAMPO_FECHA_CLS} w-44`} />
          </div>
          <div className="flex flex-col gap-1">
            <label htmlFor={`${id}-hasta`} className={ETIQUETA_CLS}>
              Hasta
            </label>
            <input id={`${id}-hasta`} type="date" value={filtros.hasta} onChange={(e) => aplicar({ hasta: e.target.value })} className={`${CAMPO_FECHA_CLS} w-44`} />
          </div>
          <form
            role="search"
            aria-label="Buscar placa"
            className="flex flex-col gap-1"
            onSubmit={(e) => {
              e.preventDefault();
              aplicar({ placa: normalizarPlaca(placaTexto) });
            }}
          >
            <label htmlFor={`${id}-placa`} className={ETIQUETA_CLS}>
              Buscar placa
            </label>
            <input
              id={`${id}-placa`}
              type="search"
              maxLength={10}
              autoComplete="off"
              value={placaTexto}
              onChange={(e) => setPlacaTexto(e.target.value.toUpperCase())}
              className={`${CAMPO_CLS} w-44 uppercase tracking-[0.08em]`}
            />
          </form>
          {puedeLiquidar ? (
            <Button variant="secondary" size="sm" className="ml-auto" disabled={elegidas.length === 0} cargando={ocupado} onClick={() => void reprocesar()}>
              Reprocesar selección
            </Button>
          ) : null}
        </div>
        <div role="status" aria-live="polite" aria-atomic="true">
          {aviso ? (
            <InlineAlert tone={aviso.tono} vivo={false}>
              {aviso.texto}
            </InlineAlert>
          ) : null}
        </div>
        {contenido}
      </IndicadoresSituacion>
    </div>
  );
}
