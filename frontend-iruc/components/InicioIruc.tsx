"use client";

import { useEffect, useMemo, useState } from "react";
import { useRouter } from "next/navigation";
import { BarraProgreso } from "@flit/ui/BarraProgreso";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { iconoComo } from "@flit/ui/iconoComo";
import { VehicleLoader } from "@flit/ui/Loader";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { StatusBadge, type StatusTone } from "@flit/ui/StatusBadge";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import { SearchableSelect } from "@flit/ui/SearchableSelect";
import { SelectorColumnas } from "@flit/ui/SelectorColumnas";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { formatearFechaHora } from "@/lib/formato";
import { cargarInicio, listarCompanias, type CompaniaInicio, type DatosInicio } from "@/lib/inicio/api";
import type { RegistroHistorial, ResultadoConsulta } from "@/lib/consulta/tipos";
import { AccionesFila } from "@/components/AccionesFila";
import { ConAvisos } from "@/components/Toast";
import { habilitaciones as repoPorDefecto, type HabilitacionesRepositorio } from "@/lib/habilitaciones/repositorio";
import { useDescargaEcontrato } from "@/lib/habilitaciones/useDescargaEcontrato";
import { encabezadoFiltrable } from "@/components/tablas/EncabezadoFiltrable";
import { filtrarFilas, type ColumnaFiltro } from "@/lib/tablas/filtrar-filas";
import { useColumnasVisibles } from "@/lib/tablas/useColumnasVisibles";
import { useTablaFiltros } from "@/lib/tablas/useTablaFiltros";

/** Mismo borde y fondo que las tarjetas de cifra de la plataforma (TarjetaMetrica). */
const PANEL = "rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4";

const TONO: Record<ResultadoConsulta, StatusTone> = { Exitosa: "success", Fallida: "danger" };

const MONEDA = new Intl.NumberFormat("es-CO", { style: "currency", currency: "COP", maximumFractionDigits: 0 });

// Columnas filtrables de «Últimas consultas»: el filtro actúa sobre todo el mes y luego se recortan las últimas.
const COLUMNAS_FILTRO: ColumnaFiltro[] = [
  { id: "fecha", label: "Fecha", tipo: "fecha" },
  { id: "servicio", label: "Servicio", tipo: "texto" },
  { id: "usuario", label: "Consultado por", tipo: "texto" },
  { id: "resultado", label: "Resultado", tipo: "seleccion", opciones: (["Exitosa", "Fallida"] as const).map((v) => ({ value: v, label: v })) },
];
const ACCESORES = {
  columnas: {
    fecha: (r: RegistroHistorial) => r.fecha,
    servicio: (r: RegistroHistorial) => r.servicio,
    usuario: (r: RegistroHistorial) => r.nombreUsuario || "Usuario de la compañía",
    resultado: (r: RegistroHistorial) => r.resultado,
  },
  busqueda: (r: RegistroHistorial) => [r.servicio, r.nombreUsuario],
};

/** Cuántas consultas mostrar en el inicio. El historial completo está en «Historial». */
const ULTIMAS = 5;

const TEXTO_COLUMNA: Record<string, string> = {
  fecha: "Fecha",
  servicio: "Servicio",
  compania: "Compañía",
  usuario: "Consultado por",
  resultado: "Resultado",
  cobro: "Cobro",
};

/**
 * Inicio de IRUC: cupo del ciclo, consultas de hoy, gasto del mes, fallidas, últimas consultas, consumo por servicio y
 * servicios disponibles. Todo sale de core-iruc: el cupo de `/servicios`, el historial y el reporte del cliente.
 */
export function InicioIruc(props: PropsInicio) {
  return (
    <ConAvisos>
      <Inicio {...props} />
    </ConAvisos>
  );
}

interface PropsInicio {
  cargar?: (companiaId?: string) => Promise<DatosInicio>;
  companias?: () => Promise<CompaniaInicio[]>;
  /** Solo el Super Admin ve todas las compañías y elige una en el selector. */
  superAdmin?: boolean;
  /** Super Admin o Admin de la compañía: ve «Descargar econtrato» en sus servicios (HU #15182). */
  puedeDescargarEcontrato?: boolean;
  repo?: Pick<HabilitacionesRepositorio, "descargarEcontrato">;
}

function Inicio({
  cargar = cargarInicio,
  companias = listarCompanias,
  superAdmin = false,
  puedeDescargarEcontrato = false,
  repo = repoPorDefecto,
}: PropsInicio) {
  const router = useRouter();
  const { descargando, descargar } = useDescargaEcontrato(repo);
  const [intento, setIntento] = useState(0);
  // Compañía elegida en el selector del Super Admin; vacío = todas. Cambiarla vuelve a cargar el inicio.
  const [compania, setCompania] = useState("");
  const [opciones, setOpciones] = useState<CompaniaInicio[]>([]);
  const clave = `${intento}|${compania}`;
  const [estado, setEstado] = useState<{ clave: string; datos: DatosInicio | null } | null>(null);

  useEffect(() => {
    let vigente = true;
    cargar(compania || undefined)
      .then((datos) => vigente && setEstado({ clave, datos }))
      .catch(() => vigente && setEstado({ clave, datos: null }));
    return () => {
      vigente = false;
    };
  }, [cargar, clave, compania]);

  useEffect(() => {
    if (!superAdmin) return;
    let vigente = true;
    companias().then((lista) => vigente && setOpciones(lista));
    return () => {
      vigente = false;
    };
  }, [companias, superAdmin]);

  // Una compañía puede tener filas de habilitación con nombres distintos (cada una guarda el suyo). El nombre oficial
  // sale de la lista de compañías de Identidad, por tenant; si la compañía no está en esa lista, queda el guardado.
  const nombreOficial = useMemo(() => new Map(opciones.map((c) => [c.id, c.nombre])), [opciones]);
  const etiquetaCompania = (companiaId?: string, guardado?: string) => (companiaId && nombreOficial.get(companiaId)) || guardado;

  const actual = estado?.clave === clave ? estado : null;
  const datos = actual?.datos ?? null;
  const status: UiStatus = !actual ? "loading" : datos === null ? "error" : "ready";
  const filtros = useTablaFiltros({ columnas: COLUMNAS_FILTRO });
  const delMes = useMemo(() => datos?.consultasDelMes ?? [], [datos]);
  const ultimas = useMemo(
    () => filtrarFilas(delMes, filtros.condiciones, filtros.busqueda, ACCESORES).slice(0, ULTIMAS),
    [delMes, filtros.condiciones, filtros.busqueda],
  );
  const columnasTabla: DataTableColumn<RegistroHistorial>[] = [
    { key: "fecha", header: encabezadoFiltrable(COLUMNAS_FILTRO, "fecha", filtros), render: (r) => formatearFechaHora(r.fecha) },
    { key: "servicio", header: encabezadoFiltrable(COLUMNAS_FILTRO, "servicio", filtros), render: (r) => <span className="font-semibold">{r.servicio}</span> },
    // Solo el Super Admin ve de qué compañía es cada consulta; el resto solo ve la suya.
    ...(superAdmin ? [{ key: "compania", header: "Compañía", render: (r: RegistroHistorial) => etiquetaCompania(r.companiaId, r.compania) ?? "—" }] : []),
    { key: "usuario", header: encabezadoFiltrable(COLUMNAS_FILTRO, "usuario", filtros), render: (r) => r.nombreUsuario || "Usuario de la compañía" },
    { key: "resultado", header: encabezadoFiltrable(COLUMNAS_FILTRO, "resultado", filtros), render: (r) => <StatusBadge label={r.resultado} tone={TONO[r.resultado]} /> },
    { key: "cobro", header: "Cobro", render: (r) => (r.resultado === "Exitosa" ? "Descontada" : "No descontada") },
  ];

  // Columnas elegibles de «Últimas consultas»; «Compañía» solo existe para el Super Admin.
  const opcionesColumnas = useMemo(
    () => columnasTabla.map((c) => ({ clave: c.key, texto: TEXTO_COLUMNA[c.key] })),
    // eslint-disable-next-line react-hooks/exhaustive-deps -- depende solo de si hay columna Compañía
    [superAdmin],
  );
  const clavesColumnas = useMemo(() => opcionesColumnas.map((c) => c.clave), [opcionesColumnas]);
  const columnasVisibles = useColumnasVisibles("inicio-ultimas", clavesColumnas, undefined, (ocultas) => ocultas.forEach((c) => filtros.quitarColumna(c)));
  const columnas = columnasTabla.filter((c) => columnasVisibles.esVisible(c.key));

  const cupo = useMemo(() => {
    if (!datos) return { total: 0, usado: 0 };
    return {
      total: datos.habilitaciones.reduce((s, h) => s + h.total, 0),
      usado: datos.habilitaciones.reduce((s, h) => s + h.usado, 0),
    };
  }, [datos]);

  const quedan = cupo.total - cupo.usado;

  return (
    <section aria-labelledby="titulo-inicio" className="flex flex-col gap-4 pb-28">
      <CabeceraModulo
        as="section"
        tituloId="titulo-inicio"
        aria-labelledby="titulo-inicio"
        titulo="Inicio de IRUC"
        descripcion="Cupo del ciclo, consultas del mes y servicios disponibles"
        icono="consulta-placa"
        acciones={
          <div className="flex flex-wrap items-end justify-end gap-3">
            {superAdmin && opciones.length > 0 && (
              <div className="w-64">
                <SearchableSelect
                  label="Compañía"
                  options={opciones.map((c) => ({ value: c.id, label: c.nombre }))}
                  value={compania}
                  defaultLabel="Todas las compañías"
                  onChange={(v) => setCompania(v)}
                />
              </div>
            )}
            <Button onClick={() => router.push("/consulta")} disabled={status !== "ready"}>
              Nueva consulta
            </Button>
          </div>
        }
      />

      <UiStateBoundary status={status} errorMessage="No se pudo cargar el inicio." onRetry={() => setIntento((n) => n + 1)}>
        {datos && (
          <>
            {cupo.total > 0 && quedan <= Math.ceil(cupo.total * 0.2) && (
              <div role="status" className="rounded-[9px] border border-[#f9ac00] bg-[#fff1cc] px-4 py-3 text-sm">
                <strong>
                  Te quedan {quedan} de {cupo.total} consultas del ciclo.
                </strong>{" "}
                Cuando se agoten, las consultas se rechazan hasta la siguiente recarga.
              </div>
            )}

            <div className={METRICAS_GRID_CLS}>
              <TarjetaMetrica etiqueta="Cupo usado" cifra={`${cupo.usado} de ${cupo.total}`} icono="consulta-placa" pie={`Quedan ${quedan} consultas del ciclo`} />
              <TarjetaMetrica etiqueta="Consultas hoy" cifra={datos.consultasHoy} icono="rapido" pie="Exitosas y fallidas" />
              <TarjetaMetrica etiqueta="Gasto del mes" cifra={MONEDA.format(datos.gastoDelMes)} icono="reportes" pie="Lo que paga la compañía en consultas" />
              <TarjetaMetrica
                etiqueta="Fallidas del mes"
                cifra={datos.fallidasDelMes}
                icono="historial-placa"
                pie="Quedan registradas; no se cobran"
                pendiente={datos.fallidasDelMes > 0}
              />
            </div>

            <div className="grid gap-4 lg:grid-cols-[minmax(0,2fr)_minmax(0,1fr)]">
              <div className="flex min-w-0 flex-col gap-4">
                <section aria-labelledby="titulo-ultimas" className={PANEL}>
                  <h2 id="titulo-ultimas" className="mb-1 text-base font-semibold">
                    Últimas consultas
                  </h2>
                  <p className="mb-3 text-sm text-[color:var(--di-text-tertiary)]">Las fallidas quedan registradas, pero no se cobran.</p>
                  <div className="mb-3 flex justify-end">
                    <SelectorColumnas columnas={opcionesColumnas} visibles={columnasVisibles.visibles} onCambio={columnasVisibles.setVisibles} contador />
                  </div>
                  {datos.consultasDelMes.length === 0 ? (
                    <p className="text-sm text-[color:var(--di-text-tertiary)]">Todavía no hay consultas este mes.</p>
                  ) : ultimas.length === 0 ? (
                    <p className="text-sm text-[color:var(--di-text-tertiary)]">Ninguna consulta coincide con los filtros elegidos.</p>
                  ) : (
                    <DataTable ariaLabel="Últimas consultas" columns={columnas} rows={ultimas} getRowKey={(r) => r.id} />
                  )}
                  <div className="mt-3">
                    <Button variant="secondary" onClick={() => router.push("/historial")}>
                      Ver historial completo
                    </Button>
                  </div>
                </section>

                <section aria-labelledby="titulo-consumo" className={PANEL}>
                  <h2 id="titulo-consumo" className="mb-3 text-base font-semibold">
                    Consumo por servicio
                  </h2>
                  {datos.habilitaciones.length === 0 ? (
                    <p className="text-sm text-[color:var(--di-text-tertiary)]">No hay servicios habilitados.</p>
                  ) : (
                    <ul className="flex flex-col gap-4">
                      {datos.habilitaciones.map((h, i) => {
                        const pct = h.total > 0 ? Math.round((h.usado / h.total) * 100) : 0;
                        const agotado = h.total > 0 && h.usado >= h.total;
                        return (
                          <li key={`${h.id}-${i}`} className="flex min-w-0 flex-col gap-1.5">
                            <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-0.5">
                              <span className="min-w-0 break-words text-sm font-semibold text-[color:var(--di-text-primary)]">
                                {h.nombre}
                                {superAdmin && etiquetaCompania(h.companiaId, h.cliente) && (
                                  <span className="ml-2 font-normal text-[color:var(--di-text-secondary)]">· {etiquetaCompania(h.companiaId, h.cliente)}</span>
                                )}
                              </span>
                              <span className="text-sm text-[color:var(--di-text-secondary)]">
                                <strong className="text-[color:var(--di-text-primary)]">{h.usado}</strong> de {h.total} · {Math.min(100, pct)} % usado
                              </span>
                            </div>
                            <BarraProgreso etiqueta={h.nombre} valor={h.usado} maximo={h.total} textoValor={`${h.usado} de ${h.total}`} />
                            <span className="text-xs text-[color:var(--di-text-tertiary)]">
                              {agotado ? "Cupo agotado: las consultas se rechazan hasta la recarga." : `Quedan ${h.total - h.usado} consultas de este servicio.`}
                            </span>
                          </li>
                        );
                      })}
                    </ul>
                  )}
                </section>
              </div>

              <section aria-labelledby="titulo-servicios" className={`${PANEL} self-start`}>
                <h2 id="titulo-servicios" className="mb-3 text-base font-semibold">
                  Servicios disponibles
                </h2>
                {descargando ? <VehicleLoader label="Descargando el econtrato…" /> : null}
                {datos.habilitaciones.length === 0 ? (
                  <p className="text-sm text-[color:var(--di-text-tertiary)]">Tu compañía no tiene servicios habilitados.</p>
                ) : (
                  <ul className="flex flex-col gap-1">
                    {datos.habilitaciones.map((h, i) => {
                      const agotado = h.total > 0 && h.usado >= h.total;
                      return (
                        <li key={`${h.id}-${i}`} className="flex min-w-0 items-start gap-3 rounded-[7px] px-2 py-2.5 hover:bg-[color:var(--di-surface-sunken)]">
                          <span
                            aria-hidden="true"
                            className={`mt-1.5 h-2.5 w-2.5 shrink-0 rounded-full ${agotado ? "bg-[color:var(--di-danger)]" : "bg-[color:var(--di-success)]"}`}
                          />
                          <div className="flex min-w-0 flex-1 flex-col">
                            <span className="break-words text-sm font-semibold leading-snug text-[color:var(--di-text-primary)]">{h.nombre}</span>
                            {superAdmin && etiquetaCompania(h.companiaId, h.cliente) && (
                              <span className="break-words text-xs text-[color:var(--di-text-secondary)]">{etiquetaCompania(h.companiaId, h.cliente)}</span>
                            )}
                            <span className="text-xs text-[color:var(--di-text-tertiary)]">
                              {agotado ? "Cupo agotado" : `${h.total - h.usado} consultas disponibles`}
                            </span>
                          </div>
                          {puedeDescargarEcontrato && h.econtrato ? (
                            <AccionesFila
                              ariaLabel={`Acciones para ${h.nombre}`}
                              items={[
                                {
                                  key: "descargar",
                                  label: "Descargar econtrato",
                                  icon: iconoComo("nube-bajar"),
                                  disabled: descargando === h.econtrato.habilitacionId,
                                  onSelect: () => void descargar(h.econtrato!.habilitacionId, h.econtrato!.nombre),
                                },
                              ]}
                            />
                          ) : null}
                        </li>
                      );
                    })}
                  </ul>
                )}
              </section>
            </div>
          </>
        )}
      </UiStateBoundary>
    </section>
  );
}
