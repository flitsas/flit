"use client";

import { useEffect, useEffectEvent, useId, useState, type ReactNode } from "react";
import Link from "next/link";
import { Button } from "@flit/ui/Button";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import {
  BOTON_REINTENTAR_CLS,
  CABECERA_TABLA_CLS,
  CABECERA_TABLA_ESTILO,
  CAMPO_CLS,
  CELDA_TABLA_CLS,
  CONTENEDOR_TABLA_CLS,
  ERROR_CLS,
  ETIQUETA_CLS,
  FILA_TABLA_CLS,
  FOCO_CLS,
  TARJETA_CLS,
  TEXTO_SECUNDARIO_CLS,
} from "@/components/comun/estilos";
import { BotonesExportar } from "@/components/reportes/BotonesExportar";
import { ApiError } from "@/lib/api";
import { hrefConEmpresa } from "@/lib/empresaSeleccionada";
import { mensajeErrorFijo } from "@/lib/errores";
import { formatoEntero, formatoFechaHora, formatoMonto, MONTO_SIN_DATO } from "@/lib/estadisticas/formato";
import {
  guardarPresupuesto,
  obtenerAuditoria,
  obtenerComposicion,
  obtenerDescuentos,
  obtenerKpis,
  obtenerProyeccion,
  urlExportarAuditoria,
} from "@/lib/flota/api";
import { TEXTO_SIN_FECHA_LIMITE } from "@/lib/flota/textos";
import type { FiltrosGerencial, GrupoComposicion } from "@/lib/flota/tipos";
import { formatoFechaDia, normalizarPlaca } from "@/lib/liquidaciones/formato";
import { descargarArchivo, mensajeExportacion } from "@/lib/reportes/api";
import { ETIQUETA_ESTADO_OBLIGACION, ETIQUETA_FUENTE_PAGO, TEXTO_TOPE_PDF_FLOTA, type FormatoExportacion } from "@/lib/reportes/catalogo";

type Carga<T> = { tipo: "cargando" } | { tipo: "error"; error: unknown } | { tipo: "listo"; dato: T };

/** Carga de una vista gerencial con sus cuatro estados; `clave` reinicia (filtros, compañía, recarga). */
function useCarga<T>(clave: string, cargar: (signal: AbortSignal) => Promise<T>, activa = true): [Carga<T>, () => void] {
  const [estado, setEstado] = useState<{ clave: string; carga: Carga<T> } | null>(null);
  const [vuelta, setVuelta] = useState(0);
  const pedir = useEffectEvent(cargar);
  const completa = `${clave}|${vuelta}`;
  useEffect(() => {
    if (!activa) return;
    const control = new AbortController();
    pedir(control.signal).then(
      (dato) => {
        if (!control.signal.aborted) setEstado({ clave: completa, carga: { tipo: "listo", dato } });
      },
      (error: unknown) => {
        if (!control.signal.aborted) setEstado({ clave: completa, carga: { tipo: "error", error } });
      },
    );
    return () => control.abort();
  }, [completa, activa]);
  return [estado?.clave === completa ? estado.carga : { tipo: "cargando" }, () => setVuelta((n) => n + 1)];
}

function Fallo({ error, onReintentar }: { error: unknown; onReintentar: () => void }) {
  return (
    <InlineAlert
      tone="error"
      title="No se pudo cargar la vista"
      action={
        <button type="button" onClick={onReintentar} className={BOTON_REINTENTAR_CLS}>
          Reintentar
        </button>
      }
    >
      {mensajeErrorFijo(error, "Revisa tu conexión e intenta de nuevo.")}
    </InlineAlert>
  );
}

const monto = (v: number | null | undefined) =>
  typeof v === "number" ? <span className="tabular-nums">{formatoMonto(v)}</span> : <span className="text-[color:var(--di-text-tertiary)]">{MONTO_SIN_DATO}</span>;

interface VistaProps {
  filtros: FiltrosGerencial;
  empresa: string | null;
}

// ── F7 · Resumen y presupuesto ───────────────────────────────────────────────────────────────────────────────────────

/**
 * F7: cascada Presupuesto → Liquidado → Descuento informado por el portal → Pagado → Pendiente y los KPI con su mezcla de
 * fuentes («X % informado o registrado · Y % inferido»). Sin presupuesto: el aviso y la cascada desde Liquidado. «Editar
 * presupuesto» con impuestos.gerencial.presupuesto.editar (D2).
 */
export function VistaResumen({ filtros, empresa, puedeEditarPresupuesto }: VistaProps & { puedeEditarPresupuesto: boolean }) {
  const id = useId();
  const [carga, recargar] = useCarga(JSON.stringify([filtros, empresa]), (signal) => obtenerKpis(filtros, { empresa, signal }));
  const [editando, setEditando] = useState(false);
  const [valor, setValor] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [guardando, setGuardando] = useState(false);

  async function guardar() {
    const n = Number(valor);
    if (!valor.trim() || !Number.isFinite(n) || n <= 0) return setError("El presupuesto debe ser mayor que cero");
    setError(null);
    setGuardando(true);
    try {
      await guardarPresupuesto(filtros.anio, n, empresa);
      setEditando(false);
      recargar();
    } catch (e) {
      setError(mensajeErrorFijo(e, "No se guardó el presupuesto. Intenta de nuevo.", { PRESUPUESTO_INVALIDO: "El presupuesto debe ser mayor que cero" }));
    } finally {
      setGuardando(false);
    }
  }

  if (carga.tipo === "cargando") return <VehicleLoader label="Calculando el resumen…" />;
  if (carga.tipo === "error") return <Fallo error={carga.error} onReintentar={recargar} />;
  const k = carga.dato;
  const pasos: Array<[string, number | null]> = [
    ...(k.presupuesto !== null ? ([["Presupuesto", k.presupuesto]] as Array<[string, number | null]>) : []),
    ["Liquidado", k.cascada.liquidado],
    ["Descuento informado por el portal", k.cascada.descuentoInformado],
    ["Pagado", k.cascada.pagado],
    ["Pendiente", k.cascada.pendiente],
  ];
  return (
    <div className="flex flex-col gap-4">
      {k.presupuesto === null ? (
        <InlineAlert tone="info" vivo={false}>
          {`Define el presupuesto ${filtros.anio} para ver la ejecución`}
        </InlineAlert>
      ) : null}
      <section className={TARJETA_CLS} aria-labelledby={`${id}-titulo`}>
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h3 id={`${id}-titulo`} className="text-base font-semibold text-flit-primary">
            {`Ejecución presupuestal ${filtros.anio}`}
          </h3>
          {puedeEditarPresupuesto && !editando ? (
            <Button variant="secondary" size="sm" onClick={() => setEditando(true)}>
              Editar presupuesto
            </Button>
          ) : null}
        </div>
        {editando ? (
          <div className="mt-3 flex flex-wrap items-end gap-2">
            <div className="flex flex-col gap-1">
              <label htmlFor={`${id}-presupuesto`} className={ETIQUETA_CLS}>
                {`Presupuesto ${filtros.anio}`}
              </label>
              <input
                id={`${id}-presupuesto`}
                type="number"
                inputMode="numeric"
                min={1}
                value={valor}
                onChange={(e) => setValor(e.target.value)}
                aria-invalid={error ? true : undefined}
                aria-describedby={error ? `${id}-error` : undefined}
                className={`${CAMPO_CLS} w-56 tabular-nums`}
              />
            </div>
            <Button size="sm" onClick={() => void guardar()} cargando={guardando}>
              Guardar presupuesto
            </Button>
            <Button variant="ghost" size="sm" onClick={() => setEditando(false)} disabled={guardando}>
              Cancelar
            </Button>
            {error ? (
              <p id={`${id}-error`} role="alert" className={`${ERROR_CLS} w-full`}>
                {error}
              </p>
            ) : null}
          </div>
        ) : null}
        <ol aria-label={`Cascada presupuestal ${filtros.anio}`} className="mt-3 flex flex-wrap items-stretch gap-2">
          {pasos.map(([nombre, v], i) => (
            <li key={nombre} className="flex min-w-40 flex-1 flex-col gap-1 rounded-[9px] border border-border p-3">
              <span className={TEXTO_SECUNDARIO_CLS}>{nombre}</span>
              <strong className="text-lg text-flit-primary">{monto(v)}</strong>
              {i < pasos.length - 1 ? <span className="sr-only">, luego</span> : null}
            </li>
          ))}
        </ol>
      </section>
      <div className="grid gap-3 md:grid-cols-2 lg:grid-cols-3">
        {k.kpis.map((kpi) => (
          <section key={kpi.clave} className={TARJETA_CLS} aria-label={kpi.nombre}>
            <h3 className="text-sm font-semibold text-flit-primary">{kpi.nombre}</h3>
            <p className="text-xl font-bold">{kpi.unidad === "PORCENTAJE" ? (kpi.valor === null ? MONTO_SIN_DATO : `${formatoEntero(kpi.valor)} %`) : monto(kpi.valor)}</p>
            <p className={TEXTO_SECUNDARIO_CLS}>{`${formatoEntero(kpi.porcentajeInformado ?? 0)} % informado o registrado · ${formatoEntero(kpi.porcentajeInferido ?? 0)} % inferido`}</p>
            {kpi.vigenciasSinDato > 0 ? <p className={TEXTO_SECUNDARIO_CLS}>{`${formatoEntero(kpi.vigenciasSinDato)} vigencias sin dato`}</p> : null}
          </section>
        ))}
      </div>
    </div>
  );
}

// ── F8 · Descuento informado y recibos por vencer ────────────────────────────────────────────────────────────────────

function Tabla({ titulo, columnas, children, derecha = [] }: { titulo: string; columnas: string[]; children: ReactNode; derecha?: string[] }) {
  return (
    <div className={CONTENEDOR_TABLA_CLS}>
      <table aria-label={titulo} className="w-full min-w-[640px] border-collapse text-sm">
        <thead>
          <tr>
            {columnas.map((c) => (
              <th key={c} scope="col" className={`${CABECERA_TABLA_CLS} ${derecha.includes(c) ? "text-right" : ""}`} style={CABECERA_TABLA_ESTILO}>
                {c}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>{children}</tbody>
      </table>
    </div>
  );
}

/** F8 (D3=c, D6=b): descuento informado por el portal por departamento (sin porcentajes ni tramos) y recibos por vencer. */
export function VistaDescuentos({ filtros, empresa }: VistaProps) {
  const [carga, recargar] = useCarga(JSON.stringify([filtros, empresa]), (signal) => obtenerDescuentos(filtros, { empresa, signal }));
  if (carga.tipo === "cargando") return <VehicleLoader label="Cargando descuentos y vencimientos…" />;
  if (carga.tipo === "error") return <Fallo error={carga.error} onReintentar={recargar} />;
  const d = carga.dato;
  const sinFecha = new Set(d.porDepartamento.filter((x) => x.sinFechaLimite).map((x) => x.nombre));
  const recibos = d.recibosPorVencer.filter((r) => !sinFecha.has(r.departamento));
  return (
    <div className="flex flex-col gap-4">
      <h3 className="text-base font-semibold text-flit-primary">Descuento informado por el portal</h3>
      <Tabla titulo="Descuento informado por el portal" columnas={["Departamento", "Descuento informado por el portal", "Fecha límite"]} derecha={["Descuento informado por el portal"]}>
        {d.porDepartamento.map((x) => (
          <tr key={x.codigo} className={FILA_TABLA_CLS}>
            <th scope="row" className={`${CELDA_TABLA_CLS} text-left`}>
              {x.nombre}
            </th>
            <td className={`${CELDA_TABLA_CLS} text-right`}>{x.sinDatoDescuento ? monto(null) : monto(x.descuentoInformado)}</td>
            <td className={CELDA_TABLA_CLS}>{x.sinFechaLimite ? TEXTO_SIN_FECHA_LIMITE : "Informada por el portal"}</td>
          </tr>
        ))}
      </Tabla>
      <h3 className="text-base font-semibold text-flit-primary">Recibos por vencer</h3>
      {recibos.length === 0 ? (
        <EstadoVacio nivelTitulo={4} titulo="No hay recibos por vencer" />
      ) : (
        <Tabla titulo="Recibos por vencer" columnas={["Departamento", "Placas", "Fecha límite", "Total a desembolsar"]} derecha={["Placas", "Total a desembolsar"]}>
          {recibos.map((r) => (
            <tr key={`${r.departamento}-${r.fechaLimite}`} className={FILA_TABLA_CLS}>
              <th scope="row" className={`${CELDA_TABLA_CLS} text-left`}>
                {r.departamento}
              </th>
              <td className={`${CELDA_TABLA_CLS} text-right tabular-nums`}>{formatoEntero(r.placas)}</td>
              <td className={CELDA_TABLA_CLS}>{formatoFechaDia(r.fechaLimite)}</td>
              <td className={`${CELDA_TABLA_CLS} text-right`}>{monto(r.totalADesembolsar)}</td>
            </tr>
          ))}
        </Tabla>
      )}
    </div>
  );
}

// ── F9 · Composición ─────────────────────────────────────────────────────────────────────────────────────────────────

export const NO_DISPONIBLE_AMBIENTE = "No disponible en este ambiente";

function Grupo({ titulo, grupos }: { titulo: string; grupos: GrupoComposicion[] | null }) {
  return (
    <section className={`${TARJETA_CLS} flex flex-col gap-2`}>
      <h3 className="text-sm font-semibold text-flit-primary">{titulo}</h3>
      {grupos === null ? (
        <p className={TEXTO_SECUNDARIO_CLS}>{NO_DISPONIBLE_AMBIENTE}</p>
      ) : grupos.length === 0 ? (
        <p className={TEXTO_SECUNDARIO_CLS}>Sin placas en este filtro.</p>
      ) : (
        <Tabla titulo={titulo} columnas={["Grupo", "Placas", "Total"]} derecha={["Placas", "Total"]}>
          {grupos.map((g) => (
            <tr key={g.etiqueta} className={FILA_TABLA_CLS}>
              <th scope="row" className={`${CELDA_TABLA_CLS} text-left`}>
                {g.etiqueta}
              </th>
              <td className={`${CELDA_TABLA_CLS} text-right tabular-nums`}>{formatoEntero(g.placas)}</td>
              <td className={`${CELDA_TABLA_CLS} text-right`}>{monto(g.total)}</td>
            </tr>
          ))}
        </Tabla>
      )}
    </section>
  );
}

/** F9: flota por departamento, servicio, energía y antigüedad; energía y antigüedad dependen de G-12 (`atributosFlota`). */
export function VistaComposicion({ filtros, empresa, atributosFlota }: VistaProps & { atributosFlota: boolean }) {
  const [carga, recargar] = useCarga(JSON.stringify([filtros, empresa]), (signal) => obtenerComposicion(filtros, { empresa, signal }));
  if (carga.tipo === "cargando") return <VehicleLoader label="Cargando la composición de la flota…" />;
  if (carga.tipo === "error") return <Fallo error={carga.error} onReintentar={recargar} />;
  const c = carga.dato;
  return (
    <div className="grid gap-3 lg:grid-cols-2">
      <Grupo titulo="Por departamento" grupos={c.porDepartamento} />
      <Grupo titulo="Por servicio" grupos={c.porServicio} />
      <Grupo titulo="Por energía" grupos={atributosFlota ? c.porEnergia : null} />
      <Grupo titulo="Por antigüedad" grupos={atributosFlota ? c.porAntiguedad : null} />
    </div>
  );
}

// ── F10 · Auditoría ──────────────────────────────────────────────────────────────────────────────────────────────────

const REGLAS_CIERRE: Readonly<Record<string, string>> = {
  PAZ_Y_SALVO: "Paz y salvo",
  DESAPARECE_CON_DEUDA: "Desapareció con deuda de otras vigencias",
  SIN_OBLIGACION: "Sin obligación",
  PRESCRIPCION_PROBABLE: "Prescripción probable",
  TRASLADO: "Traslado",
};

/**
 * F10/F11: auditoría placa a placa. Buscar por placa; cada vigencia enlaza al detalle de la placa con la ejecución que la
 * cerró expandida (?ejecucion=). La fila muestra la regla de cierre y las fechas de las ejecuciones que la determinaron.
 * Exportación Excel (o .zip con partes por encima de 50.000 filas, D15) y PDF hasta 1.000 filas.
 */
export function VistaAuditoria({ filtros, empresa, puedeExportar }: VistaProps & { puedeExportar: boolean }) {
  const id = useId();
  const [texto, setTexto] = useState("");
  const [placa, setPlaca] = useState<string | null>(null);
  const [carga, recargar] = useCarga(JSON.stringify([filtros, empresa, placa]), (signal) => obtenerAuditoria(filtros, placa ?? "", 1, 20, { empresa, signal }), placa !== null);
  const [enVuelo, setEnVuelo] = useState<Record<FormatoExportacion, boolean>>({ excel: false, pdf: false });
  const [errorExportar, setErrorExportar] = useState<string | null>(null);

  function exportar(formato: FormatoExportacion) {
    setErrorExportar(null);
    setEnVuelo((e) => ({ ...e, [formato]: true }));
    descargarArchivo(urlExportarAuditoria(formato, filtros, empresa), `auditoria-gerencial.${formato === "excel" ? "xlsx" : "pdf"}`)
      .catch((e: unknown) => setErrorExportar(mensajeExportacion(e, formato)))
      .finally(() => setEnVuelo((e) => ({ ...e, [formato]: false })));
  }

  let cuerpo: ReactNode = <p className={TEXTO_SECUNDARIO_CLS}>Busca una placa para ver sus obligaciones.</p>;
  if (placa !== null) {
    if (carga.tipo === "cargando") cuerpo = <VehicleLoader label="Buscando…" />;
    else if (carga.tipo === "error")
      cuerpo = carga.error instanceof ApiError && carga.error.status === 404 ? <EstadoVacio nivelTitulo={4} titulo="Sin resultados" /> : <Fallo error={carga.error} onReintentar={recargar} />;
    else if (carga.dato.items.length === 0) cuerpo = <EstadoVacio nivelTitulo={4} titulo="Sin resultados" />;
    else
      cuerpo = (
        <div className="flex flex-col gap-3">
          {puedeExportar ? (
            <BotonesExportar
              total={carga.dato.total}
              cargando={false}
              avisoId={`${id}-aviso`}
              enVuelo={enVuelo}
              error={errorExportar}
              onExportar={exportar}
              topes={{ excel: null, pdf: 1000 }}
              textoTope={{ pdf: TEXTO_TOPE_PDF_FLOTA }}
            />
          ) : null}
          <p id={`${id}-aviso`} className="sr-only">
            Cada descarga queda registrada con tu usuario.
          </p>
          <Tabla titulo="Auditoría placa a placa" columnas={["Placa", "Vigencia", "Estado", "Fuente del pago", "Regla de cierre", "Total"]} derecha={["Total"]}>
            {carga.dato.items.map((f) => (
              <tr key={f.obligacionId} className={FILA_TABLA_CLS}>
                <td className={`${CELDA_TABLA_CLS} font-semibold uppercase tracking-[0.08em]`}>{f.placa}</td>
                <td className={CELDA_TABLA_CLS}>
                  <Link
                    href={hrefConEmpresa(
                      `/liquidaciones/placas/${encodeURIComponent(f.placa)}${f.ejecucionCierreId ? `?ejecucion=${encodeURIComponent(f.ejecucionCierreId)}` : ""}`,
                      empresa,
                    )}
                    className={`font-semibold text-[var(--flit-brand-ink)] underline underline-offset-2 ${FOCO_CLS}`}
                  >
                    {String(f.vigencia)}
                  </Link>
                </td>
                <td className={CELDA_TABLA_CLS}>{ETIQUETA_ESTADO_OBLIGACION[f.estado] ?? "Sin clasificar"}</td>
                <td className={CELDA_TABLA_CLS}>{f.fuentePago ? ETIQUETA_FUENTE_PAGO[f.fuentePago] : "—"}</td>
                <td className={CELDA_TABLA_CLS}>
                  {f.reglaCierre ? (
                    <span className="flex flex-col">
                      <span>{REGLAS_CIERRE[f.reglaCierre] ?? "Sin clasificar"}</span>
                      <span className={TEXTO_SECUNDARIO_CLS}>{f.ejecucionesCierre.map((e) => formatoFechaHora(e.fecha)).join(" → ")}</span>
                    </span>
                  ) : (
                    "—"
                  )}
                </td>
                <td className={`${CELDA_TABLA_CLS} text-right`}>{monto(f.total)}</td>
              </tr>
            ))}
          </Tabla>
        </div>
      );
  }

  return (
    <div className="flex flex-col gap-3">
      <form
        role="search"
        aria-label="Buscar placa en la auditoría"
        className="flex flex-wrap items-end gap-2"
        onSubmit={(e) => {
          e.preventDefault();
          setPlaca(normalizarPlaca(texto));
        }}
      >
        <div className="flex flex-col gap-1">
          <label htmlFor={`${id}-placa`} className={ETIQUETA_CLS}>
            Placa
          </label>
          <input id={`${id}-placa`} type="search" maxLength={10} value={texto} onChange={(e) => setTexto(e.target.value.toUpperCase())} className={`${CAMPO_CLS} w-44 uppercase`} />
        </div>
        <Button type="submit" size="sm">
          Buscar
        </Button>
      </form>
      {cuerpo}
    </div>
  );
}

// ── G3 · Proyección ──────────────────────────────────────────────────────────────────────────────────────────────────

/** G3: escenarios optimista, base y conservador del año siguiente, rotulados como estimación y sin descuento. */
export function VistaProyeccion({ anio, empresa }: { anio: number; empresa: string | null }) {
  const [carga, recargar] = useCarga(JSON.stringify([anio, empresa]), (signal) => obtenerProyeccion(anio, { empresa, signal }));
  if (carga.tipo === "cargando") return <VehicleLoader label="Calculando la proyección…" />;
  if (carga.tipo === "error") {
    if (carga.error instanceof ApiError && carga.error.status === 409)
      return (
        <InlineAlert tone="info" vivo={false}>
          {`La proyección estará disponible cuando se valide el catálogo ${anio}`}
        </InlineAlert>
      );
    return <Fallo error={carga.error} onReintentar={recargar} />;
  }
  const p = carga.dato;
  return (
    <div className="flex flex-col gap-3">
      <InlineAlert tone="warning" vivo={false}>
        Estimación, no es una liquidación
      </InlineAlert>
      <div className="grid gap-3 md:grid-cols-3">
        {p.escenarios.map((e) => (
          <section key={e.clave} className={TARJETA_CLS} aria-label={`Escenario ${e.nombre}`}>
            <h3 className="text-sm font-semibold text-flit-primary">{e.nombre}</h3>
            <p className="text-xl font-bold">{monto(e.total)}</p>
          </section>
        ))}
      </div>
      {p.vehiculosAcantilado ? <p className={TEXTO_SECUNDARIO_CLS}>{`${formatoEntero(p.vehiculosAcantilado)} vehículos cambian de rango de tarifa`}</p> : null}
    </div>
  );
}
